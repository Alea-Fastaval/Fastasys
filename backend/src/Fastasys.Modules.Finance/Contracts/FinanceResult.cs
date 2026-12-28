namespace Fastasys.ApiService.Modules.Finance.Contracts;

public enum FinanceStatus { Ok, Invalid, Conflict, NotFound }
public record FinanceResult(FinanceStatus Status, object? Value = null);
