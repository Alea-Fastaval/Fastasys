using System.Net.Mail;
using System.Security.Claims;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using System.Security.Cryptography;
using Fastasys.ApiService.Modules.Communications.Contracts;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Controllers;

public record PrivilegeDto(int Id, string Name, string Key);

public record RoleDto(int Id, string Name, string Description, List<PrivilegeDto> Privileges);

public record UserDto(
    int Id,
    string Username,
    string Email,
    string FirstName,
    string LastName,
    bool IsActive,
    DateTime CreatedAt,
    DateTime? LastLoginAt,
    List<RoleDto> Roles,
    string? WelcomeEmailStatus = null
);

public record CreateUserRequestDto(
    string Username,
    string? Password,
    string Email,
    string FirstName,
    string LastName,
    bool IsActive,
    List<int> RoleIds,
    bool SendWelcomeEmail = false
);

public record UpdateUserRequestDto(
    string Email,
    string FirstName,
    string LastName,
    bool IsActive,
    string? Password,
    List<int> RoleIds
);

public record CreateRoleRequestDto(string Name, string Description, List<int> PrivilegeIds);

public record UpdateRoleRequestDto(string Name, string Description, List<int> PrivilegeIds);

[ApiController]
[Route("api/[controller]")]
[Authorize(Roles = RequireActiveAdminFilter.Role)]
[TypeFilter(typeof(RequireActiveAdminFilter))]
[AuditChanges]
public class UsersController(FastasysDbContext db, ITemplateMailSender? mail = null, IConfiguration? configuration = null) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<IEnumerable<UserDto>>> GetAll([FromQuery] string? search, [FromQuery] int? roleId)
    {
        var query = db
            .Users.Include(u => u.UserRoles)
                .ThenInclude(ur => ur.Role)
                    .ThenInclude(r => r.RolePrivileges)
                        .ThenInclude(rp => rp.Privilege)
            .AsNoTracking();

        if (!string.IsNullOrWhiteSpace(search))
        {
            var searchLower = search.ToLower();
            query = query.Where(u =>
                u.Username.ToLower().Contains(searchLower)
                || u.Email.ToLower().Contains(searchLower)
                || u.FirstName.ToLower().Contains(searchLower)
                || u.LastName.ToLower().Contains(searchLower)
            );
        }

        if (roleId.HasValue)
        {
            query = query.Where(u => u.UserRoles.Any(ur => ur.RoleId == roleId.Value));
        }

        var users = await query.OrderByDescending(u => u.Id).Select(u => MapToUserDto(u)).ToListAsync();

        return Ok(users);
    }

    [HttpGet("{id:int}")]
    public async Task<ActionResult<UserDto>> GetById(int id)
    {
        var user = await db
            .Users.Include(u => u.UserRoles)
                .ThenInclude(ur => ur.Role)
                    .ThenInclude(r => r.RolePrivileges)
                        .ThenInclude(rp => rp.Privilege)
            .FirstOrDefaultAsync(u => u.Id == id);

        if (user == null)
            return NotFound(new { message = "User not found" });

        return Ok(MapToUserDto(user));
    }

    [HttpPost]
    public async Task<ActionResult<UserDto>> Create([FromBody] CreateUserRequestDto dto, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(dto.Username) || (!dto.SendWelcomeEmail && string.IsNullOrWhiteSpace(dto.Password)))
        {
            return BadRequest(new { message = "Username and Password are required" });
        }

        string? temporaryPassword = null;
        Uri? loginUrl = null;
        if (dto.SendWelcomeEmail)
        {
            if (!dto.IsActive || dto.Username.Any(char.IsControl)
                || !MailAddress.TryCreate(dto.Email?.Trim(), out var recipient)
                || recipient.Address != dto.Email.Trim())
                return BadRequest(new { code = "invalidWelcomeEmailUser" });
            if (mail?.IsConfigured != true)
                return BadRequest(new { code = "welcomeEmailUnavailable", reason = "smtp" });
            if (!Uri.TryCreate(configuration?["TemplateMail:LoginUrl"], UriKind.Absolute, out loginUrl)
                || loginUrl.Scheme != Uri.UriSchemeHttps || !string.IsNullOrEmpty(loginUrl.UserInfo)
                || !string.IsNullOrEmpty(loginUrl.Query) || !string.IsNullOrEmpty(loginUrl.Fragment))
                return BadRequest(new { code = "welcomeEmailUnavailable", reason = "loginUrl" });
            temporaryPassword = RandomNumberGenerator.GetString(
                "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789", 20);
        }

        var existingUser = await db.Users.AnyAsync(u => u.Username.ToLower() == dto.Username.Trim().ToLower());
        if (existingUser)
        {
            return BadRequest(new { message = "Username is already taken" });
        }

        var user = new User
        {
            Username = dto.Username.Trim(),
            PasswordHash = BCrypt.Net.BCrypt.HashPassword(temporaryPassword ?? dto.Password!),
            TemporaryPasswordExpiresAt = temporaryPassword is null ? null : DateTime.UtcNow.AddHours(48),
            Email = dto.Email?.Trim() ?? string.Empty,
            FirstName = dto.FirstName?.Trim() ?? string.Empty,
            LastName = dto.LastName?.Trim() ?? string.Empty,
            IsActive = dto.IsActive,
            CreatedAt = DateTime.UtcNow,
        };

        var roleIds = dto.RoleIds ?? [];
        var roles = await db.Roles.Where(role => roleIds.Contains(role.Id)).Select(role => role.Id).ToListAsync();
        foreach (var roleId in roles)
            user.UserRoles.Add(new UserRole { RoleId = roleId });

        db.Users.Add(user);
        await db.SaveChangesAsync();

        var createdUser = await db
            .Users.Include(u => u.UserRoles)
                .ThenInclude(ur => ur.Role)
                    .ThenInclude(r => r.RolePrivileges)
                        .ThenInclude(rp => rp.Privilege)
            .FirstAsync(u => u.Id == user.Id);

        string? status = null;
        if (temporaryPassword is not null)
        {
            var sent = await mail!.SendAsync("user-welcome", "da", user.Email,
                new Dictionary<string, string>
                {
                    ["username"] = user.Username,
                    ["loginUrl"] = loginUrl!.AbsoluteUri,
                    ["temporaryPassword"] = temporaryPassword,
                }, ct);
            status = sent ? "sent" : "failed";
        }

        return CreatedAtAction(nameof(GetById), new { id = user.Id }, MapToUserDto(createdUser) with { WelcomeEmailStatus = status });
    }

    [HttpPut("{id:int}")]
    public async Task<ActionResult<UserDto>> Update(int id, [FromBody] UpdateUserRequestDto dto, CancellationToken ct = default)
    {
        await using var mutation = await BeginAccountMutationAsync(ct);
        if (!await CanStillAdministerAsync(ct)) return Forbid();
        var user = await db.Users.Include(u => u.UserRoles).FirstOrDefaultAsync(u => u.Id == id, ct);

        if (user == null)
            return NotFound(new { message = "User not found" });

        var roleIds = dto.RoleIds ?? [];
        var requested = await db.Roles.Where(role => roleIds.Contains(role.Id)).Select(role => role.Id).ToListAsync(ct);
        if (await ProtectAdminAsync(user, dto.IsActive, requested, ct) is { } refusal)
            return Conflict(new { code = refusal });

        user.Email = dto.Email?.Trim() ?? string.Empty;
        user.FirstName = dto.FirstName?.Trim() ?? string.Empty;
        user.LastName = dto.LastName?.Trim() ?? string.Empty;
        user.IsActive = dto.IsActive;

        if (!string.IsNullOrWhiteSpace(dto.Password))
        {
            user.PasswordHash = BCrypt.Net.BCrypt.HashPassword(dto.Password);
            user.TemporaryPasswordExpiresAt = null;
        }

        var existingRoles = user.UserRoles.Select(link => link.RoleId).ToHashSet();
        db.UserRoles.RemoveRange(user.UserRoles.Where(link => !requested.Contains(link.RoleId)).ToArray());
        foreach (var roleId in requested.Except(existingRoles))
            user.UserRoles.Add(new UserRole { RoleId = roleId });

        await db.SaveChangesAsync(ct);
        if (mutation is not null) await mutation.CommitAsync(ct);

        var updatedUser = await db
            .Users.Include(u => u.UserRoles)
                .ThenInclude(ur => ur.Role)
                    .ThenInclude(r => r.RolePrivileges)
                        .ThenInclude(rp => rp.Privilege)
            .FirstAsync(u => u.Id == id);

        return Ok(MapToUserDto(updatedUser));
    }

    [HttpPost("{id:int}/toggle-active")]
    public async Task<ActionResult<UserDto>> ToggleActive(int id, CancellationToken ct = default)
    {
        await using var mutation = await BeginAccountMutationAsync(ct);
        if (!await CanStillAdministerAsync(ct)) return Forbid();
        var user = await db
            .Users.Include(u => u.UserRoles)
                .ThenInclude(ur => ur.Role)
                    .ThenInclude(r => r.RolePrivileges)
                        .ThenInclude(rp => rp.Privilege)
            .FirstOrDefaultAsync(u => u.Id == id);

        if (user == null)
            return NotFound(new { message = "User not found" });

        if (await ProtectAdminAsync(user, !user.IsActive, user.UserRoles.Select(link => link.RoleId).ToArray(), ct) is { } refusal)
            return Conflict(new { code = refusal });
        user.IsActive = !user.IsActive;
        await db.SaveChangesAsync(ct);
        if (mutation is not null) await mutation.CommitAsync(ct);

        return Ok(MapToUserDto(user));
    }

    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int id, CancellationToken ct = default)
    {
        await using var mutation = await BeginAccountMutationAsync(ct);
        if (!await CanStillAdministerAsync(ct)) return Forbid();
        var user = await db.Users.Include(u => u.UserRoles).FirstOrDefaultAsync(u => u.Id == id, ct);
        if (user is null) return NotFound(new { code = "userNotFound" });
        if (await ProtectAdminAsync(user, false, [], ct) is { } refusal)
            return Conflict(new { code = refusal });

        try
        {
            db.Users.Remove(user);
            await db.SaveChangesAsync(ct);
            if (mutation is not null) await mutation.CommitAsync(ct);
            return NoContent();
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.ForeignKeyViolation or PostgresErrorCodes.RestrictViolation })
        {
            // Support ownership is restricted at the database, so racing ticket writes
            // cannot be silently deleted. Deactivate accounts with protected history instead.
            return Conflict(new { code = "userHasReferences" });
        }
    }

    private int? ActorId => int.TryParse(ControllerContext.HttpContext?.User.FindFirstValue(ClaimTypes.NameIdentifier), out var id)
        ? id : null;

    private Task<bool> CanStillAdministerAsync(CancellationToken ct) => ActorId is int actor
        ? RequireActiveAdminFilter.IsActiveAdminAsync(db, actor, ct)
        : Task.FromResult(ControllerContext.HttpContext is null);

    private async Task<IDbContextTransaction?> BeginAccountMutationAsync(CancellationToken ct)
    {
        if (!db.Database.IsRelational()) return null;
        var transaction = await db.Database.BeginTransactionAsync(ct);
        try
        {
            if (db.Database.IsNpgsql())
                // Serialize account status and role changes so two administrators
                // cannot each remove the other and leave no active administrator.
                await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(1179866192, 2)", ct);
            return transaction;
        }
        catch
        {
            await transaction.DisposeAsync();
            throw;
        }
    }

    private async Task<string?> ProtectAdminAsync(User target, bool activeAfter, IReadOnlyCollection<int> roleIdsAfter, CancellationToken ct)
    {
        var adminId = await db.Roles.Where(r => r.Name == RequireActiveAdminFilter.Role).Select(r => (int?)r.Id)
            .SingleOrDefaultAsync(ct);
        var retainsAdmin = activeAfter && adminId is int roleId && roleIdsAfter.Contains(roleId);
        if (retainsAdmin) return null;
        if (ActorId == target.Id) return "cannotDisableOwnAccount";
        if (!target.IsActive || adminId is null || !target.UserRoles.Any(link => link.RoleId == adminId)) return null;
        return await db.Users.AnyAsync(u => u.Id != target.Id && u.IsActive && u.UserRoles.Any(link => link.RoleId == adminId), ct)
            ? null : "lastActiveAdmin";
    }

    [HttpGet("privileges")]
    public async Task<ActionResult<IEnumerable<PrivilegeDto>>> GetPrivileges()
    {
        var privileges = await db
            .Privileges.AsNoTracking()
            .OrderBy(p => p.Name)
            .Select(p => new PrivilegeDto(p.Id, p.Name, p.Key))
            .ToListAsync();

        return Ok(privileges);
    }

    [HttpGet("roles")]
    public async Task<ActionResult<IEnumerable<RoleDto>>> GetRoles()
    {
        var roles = await db
            .Roles.Include(r => r.RolePrivileges)
                .ThenInclude(rp => rp.Privilege)
            .AsNoTracking()
            .ToListAsync();

        var dtos = roles
            .Select(r => new RoleDto(
                r.Id,
                r.Name,
                r.Description,
                r.RolePrivileges.Select(rp => new PrivilegeDto(rp.Privilege.Id, rp.Privilege.Name, rp.Privilege.Key))
                    .ToList()
            ))
            .ToList();

        return Ok(dtos);
    }

    [HttpPost("roles")]
    public async Task<ActionResult<RoleDto>> CreateRole([FromBody] CreateRoleRequestDto dto)
    {
        if (string.IsNullOrWhiteSpace(dto.Name))
        {
            return BadRequest(new { message = "Role name is required" });
        }

        var existing = await db.Roles.AnyAsync(r => r.Name.ToLower() == dto.Name.ToLower());
        if (existing)
        {
            return BadRequest(new { message = "A role with this name already exists" });
        }

        var role = new Role { Name = dto.Name.Trim(), Description = dto.Description?.Trim() ?? string.Empty };

        var privilegeIds = dto.PrivilegeIds ?? [];
        var privileges = await db.Privileges
            .Where(privilege => privilegeIds.Contains(privilege.Id)).Select(privilege => privilege.Id).ToListAsync();
        foreach (var privilegeId in privileges)
            role.RolePrivileges.Add(new RolePrivilege { PrivilegeId = privilegeId });

        db.Roles.Add(role);
        await db.SaveChangesAsync();

        var createdRole = await db
            .Roles.Include(r => r.RolePrivileges)
                .ThenInclude(rp => rp.Privilege)
            .FirstAsync(r => r.Id == role.Id);

        return Ok(
            new RoleDto(
                createdRole.Id,
                createdRole.Name,
                createdRole.Description,
                createdRole
                    .RolePrivileges.Select(rp => new PrivilegeDto(rp.Privilege.Id, rp.Privilege.Name, rp.Privilege.Key))
                    .ToList()
            )
        );
    }

    [HttpPut("roles/{id:int}")]
    public async Task<ActionResult<RoleDto>> UpdateRole(int id, [FromBody] UpdateRoleRequestDto dto)
    {
        var role = await db.Roles.Include(r => r.RolePrivileges).FirstOrDefaultAsync(r => r.Id == id);

        if (role == null)
            return NotFound(new { message = "Role not found" });

        if (role.Name == RequireActiveAdminFilter.Role && dto.Name.Trim() != RequireActiveAdminFilter.Role)
            return BadRequest(new { message = "Cannot rename the system Admin role" });
        role.Name = dto.Name.Trim();
        role.Description = dto.Description?.Trim() ?? string.Empty;

        var privilegeIds = dto.PrivilegeIds ?? [];
        var requested = await db.Privileges
            .Where(privilege => privilegeIds.Contains(privilege.Id)).Select(privilege => privilege.Id).ToListAsync();
        var existingPrivileges = role.RolePrivileges.Select(link => link.PrivilegeId).ToHashSet();
        db.RolePrivileges.RemoveRange(role.RolePrivileges.Where(link => !requested.Contains(link.PrivilegeId)).ToArray());
        foreach (var privilegeId in requested.Except(existingPrivileges))
            role.RolePrivileges.Add(new RolePrivilege { PrivilegeId = privilegeId });

        await db.SaveChangesAsync();

        var updatedRole = await db
            .Roles.Include(r => r.RolePrivileges)
                .ThenInclude(rp => rp.Privilege)
            .FirstAsync(r => r.Id == id);

        return Ok(
            new RoleDto(
                updatedRole.Id,
                updatedRole.Name,
                updatedRole.Description,
                updatedRole
                    .RolePrivileges.Select(rp => new PrivilegeDto(rp.Privilege.Id, rp.Privilege.Name, rp.Privilege.Key))
                    .ToList()
            )
        );
    }

    [HttpDelete("roles/{id:int}")]
    public async Task<IActionResult> DeleteRole(int id)
    {
        var role = await db.Roles.FirstOrDefaultAsync(r => r.Id == id);
        if (role == null)
            return NotFound(new { message = "Role not found" });

        if (role.Name.Equals("Admin", StringComparison.OrdinalIgnoreCase))
        {
            return BadRequest(new { message = "Cannot delete the system Admin role" });
        }

        db.Roles.Remove(role);
        await db.SaveChangesAsync();

        return Ok(new { message = "Role deleted successfully" });
    }

    private static UserDto MapToUserDto(User u)
    {
        var roles = u
            .UserRoles.Select(ur => new RoleDto(
                ur.Role.Id,
                ur.Role.Name,
                ur.Role.Description,
                ur.Role.RolePrivileges.Select(rp => new PrivilegeDto(
                        rp.Privilege.Id,
                        rp.Privilege.Name,
                        rp.Privilege.Key
                    ))
                    .ToList()
            ))
            .ToList();

        return new UserDto(
            u.Id,
            u.Username,
            u.Email,
            u.FirstName,
            u.LastName,
            u.IsActive,
            u.CreatedAt,
            u.LastLoginAt,
            roles
        );
    }
}
