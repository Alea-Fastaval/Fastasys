using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Modules.Food.Catalog;
using Fastasys.ApiService.Modules.Food.Contracts;
using Fastasys.ApiService.Modules.Food.Persistence;
using Fastasys.ApiService.Modules.Participants.Contracts;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Fastasys.ApiService.Modules.Food.Orders;

public enum ServingOrderOutcome { Created, NoContent, Invalid, Missing, Conflict }
public record ServingOrderResult(ServingOrderOutcome Outcome, string? Code = null);

public sealed class ServingOrderOperations(FastasysDbContext db, IParticipantEligibility participants)
{
    public async Task<ServingOrderResult> SetOrder(int id, SetFoodOrderDto request, CancellationToken ct)
    {
        await using var transaction = await FoodOrders.LockServing(db, id, ct);
        var serving = await FoodOrders.GetServing(db, id, ct);
        if (serving is null) return new(ServingOrderOutcome.Missing, "servingNotFound");
        if (!serving.FoodTypes.Any(type => type.Id == request.FoodTypeId) || request.Quantity is not int quantity || quantity < 0)
            return new(ServingOrderOutcome.Invalid, "invalidOrder");
        if (!await participants.IsActiveAsync(request.ParticipantId, ct))
            return new(ServingOrderOutcome.Missing, "participantNotFound");

        var date = FoodDates.OrderDate(serving.Date);
        var order = await db.ParticipantFoods.FindAsync([request.ParticipantId, request.FoodTypeId, date], ct);
        if (order is null)
        {
            if (quantity > 0)
                db.ParticipantFoods.Add(new ParticipantFood { ParticipantId = request.ParticipantId, FoodTypeId = request.FoodTypeId, Date = date, Quantity = quantity });
        }
        else
        {
            if (quantity < await FoodOrders.AllocatedQuantity(db, order, ct)) return new(ServingOrderOutcome.Conflict, "orderAlreadyAllocated");
            order.Quantity = quantity;
        }

        await db.SaveChangesAsync(ct);
        if (transaction is not null) await transaction.CommitAsync(ct);
        return new(ServingOrderOutcome.NoContent);
    }

    public async Task<ServingOrderResult> OrderFood(OrderFoodDto request, CancellationToken ct)
    {
        if (request.Quantity <= 0) return new(ServingOrderOutcome.Invalid, "invalidOrder");
        await using var transaction = await FoodOrders.LockTypes(db, [request.FoodTypeId], ct);
        if (!await db.FoodTypes.AnyAsync(food => food.Id == request.FoodTypeId && food.IsActive, ct))
            return new(ServingOrderOutcome.Missing, "typeNotFound");
        if (!await participants.IsActiveAsync(request.ParticipantId, ct))
            return new(ServingOrderOutcome.Missing, "participantNotFound");

        var date = FoodDates.OrderDate(DateOnly.FromDateTime(request.Date));
        if (await db.ParticipantFoods.AnyAsync(o => o.ParticipantId == request.ParticipantId && o.FoodTypeId == request.FoodTypeId && o.Date == date, ct))
            return new(ServingOrderOutcome.Conflict, "orderExists");
        db.ParticipantFoods.Add(new ParticipantFood { ParticipantId = request.ParticipantId, FoodTypeId = request.FoodTypeId, Date = date, Quantity = request.Quantity });
        try
        {
            await db.SaveChangesAsync(ct);
            if (transaction is not null) await transaction.CommitAsync(ct);
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return new(ServingOrderOutcome.Conflict, "orderExists");
        }
        return new(ServingOrderOutcome.Created);
    }
}
