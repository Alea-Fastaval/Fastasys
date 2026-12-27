using Fastasys.ApiService.Data;
using Fastasys.ApiService.Modules.Rooms;
using Fastasys.ApiService.Modules.Rooms.Contracts;

namespace Fastasys.Tests.testHelpers;

internal static class TestRoomFacts
{
    // Use the real provider with the context supplied by the test. The provider does
    // not own that externally created context; the facts implementation is stateless.
    internal static IRoomBookingFacts Booking(FastasysDbContext db) => Create<IRoomBookingFacts>(db);
    internal static IRoomLodgingFacts Lodging(FastasysDbContext db) => Create<IRoomLodgingFacts>(db);

    private static T Create<T>(FastasysDbContext db) where T : notnull
    {
        using var services = new ServiceCollection().AddSingleton(db).AddRoomsModule().BuildServiceProvider();
        return services.GetRequiredService<T>();
    }
}
