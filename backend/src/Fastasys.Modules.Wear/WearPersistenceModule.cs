using Fastasys.ApiService.Modules.Wear.Catalog;
using Fastasys.ApiService.Modules.Wear.Contracts;
using Fastasys.ApiService.Modules.Wear.Distribution;
using Fastasys.ApiService.Modules.Wear.Orders;
using Fastasys.Modules.Wear.Persistence;
using Fastasys.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.Modules.Wear;

public static class WearPersistenceModule
{
    public static IServiceCollection AddWearPersistence(this IServiceCollection services) =>
        services.AddModuleDbContext<WearDbContext>(WearDbContext.HistoryTable, "WearFallback")
            .AddScoped<IWearTypeOperations, WearTypeOperations>()
            .AddScoped<IWearAttributes, WearAttributeOperations>()
            .AddScoped<IWearImages, WearImageOperations>()
            .AddScoped<IWearSignupWrites, WearSignupWrites>()
            .AddScoped<IReplaceWearOrders, ReplaceWearOrders>()
            .AddScoped<IWearHandoutWrites, WearHandoutWrites>()
            .AddScoped<IWearOrderEditor, WearOrderEditor>();

    public static async Task SeedDemoWearAsync(this IServiceProvider services, int participantCategoryId, int organizerCategoryId)
    {
        var db = services.GetRequiredService<WearDbContext>();
        // Demo Wear Types: a hoodie in the seeded sizes S-XL (attributes 12-15) and a cap without variants
        var hoodie = new WearType
        {
            NameDanish = "Fastaval Hoodie",
            NameEnglish = "Fastaval Hoodie",
            DescriptionDanish = "Varm hoodie med broderet logo",
            DescriptionEnglish = "Warm hoodie with embroidered logo",
            Position = 1
        };
        hoodie.Prices.Add(new WearPrice { ParticipantCategoryId = participantCategoryId, Price = 350 });
        hoodie.Prices.Add(new WearPrice { ParticipantCategoryId = organizerCategoryId, Price = 300 });
        foreach (var sizeId in new[] { 12, 13, 14, 15 })
        {
            hoodie.VariantAttributes.Add(new WearVariantAttribute { Variant = 0, AttributeId = sizeId });
        }

        var cap = new WearType
        {
            NameDanish = "Fastaval Kasket",
            NameEnglish = "Fastaval Cap",
            DescriptionDanish = "Justerbar kasket",
            DescriptionEnglish = "Adjustable snapback cap",
            Position = 2
        };
        cap.Prices.Add(new WearPrice { ParticipantCategoryId = participantCategoryId, Price = 120 });
        db.WearTypes.AddRange(hoodie, cap);

        await db.SaveChangesAsync();
    }
}
