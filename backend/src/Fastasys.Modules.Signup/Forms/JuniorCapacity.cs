namespace Fastasys.ApiService.Modules.Signup.Forms;

// Active Junior reservations have two distinct capacities. A vacancy belongs to the manual
// offer process while any reservation is waiting; a later signup cannot bypass that process.
public readonly record struct JuniorCapacity(int Total, int Reserve)
{
    public int Occupied => Total - Reserve;
    public bool RequiresReserve(int places) => Reserve > 0 || Occupied >= places;
    public bool Closed(int places, int reservePlaces) => Total >= (long)places + reservePlaces
        || (RequiresReserve(places) && Reserve >= reservePlaces);

    // Existing stored form rules compare this count to max_junior_tickets for the reserve notice.
    // While staff hold a vacancy for the waiting list, preserve that display behavior.
    public int DirectAdmissionCount(int places) => Reserve == 0 ? Total : (int)Math.Min(int.MaxValue, Math.Max(Total, (long)places + Reserve));
}
