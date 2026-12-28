namespace Fastasys.ApiService.ReadProjections.OrganizerAreas;

// Read-only compatibility projection for authorization while the consuming domains move to their own contexts.
internal sealed class AreaMembershipReference
{
    public int Id { get; set; }
    public int AreaId { get; set; }
    public int Year { get; set; }
    public int? UserId { get; set; }
    public bool IsHagContact { get; set; }
    public bool IsOrganizer { get; set; }
}
