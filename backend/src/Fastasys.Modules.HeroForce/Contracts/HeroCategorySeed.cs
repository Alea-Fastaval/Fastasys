namespace Fastasys.ApiService.Modules.HeroForce.Contracts;

public static class HeroCategorySeed
{
    public static IReadOnlyList<(int Id, string Danish, string English)> Categories { get; } =
    [
        (1, "Forplejning", "Food-handling"),
        (2, "Service", "Service"),
        (3, "Rengøring", "Cleaning"),
        (4, "Manuelt arbejde", "Manual labor"),
        (5, "Brandvagt", "Night watch"),
        (6, "James (Otto-fest tjener)", "James (Otto-celebration waiter)"),
        (7, "Ungdomslounge", "Youth lounge"),
    ];
}
