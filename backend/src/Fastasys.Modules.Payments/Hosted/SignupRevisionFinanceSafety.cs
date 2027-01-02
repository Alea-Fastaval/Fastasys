using System.Data.Common;
using Fastasys.ApiService.Modules.Payments.Contracts;
using Fastasys.Modules.Payments.Persistence;
using Fastasys.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.Modules.Payments.Hosted;

internal sealed class SignupRevisionFinanceSafety(PaymentsDbContext db) : ISignupRevisionFinanceSafety
{
    public async Task<bool> CanReduceUnpaidSignupAsync(int participantId, DbTransaction? transaction, CancellationToken ct)
    {
        if (!db.Database.IsNpgsql()) return false;
        await using var shared = transaction is null ? null : await ModuleDbContexts.EnlistPostgresAsync<PaymentsDbContext>(transaction, options => new(options), ct);
        var owner = shared ?? db;
        // Ordinary confirmation already holds the participant row. Finance's existing provider-preparation fence
        // prevents racing work, without stopping any checkout or changing a payment/job. Review reads only.
        if (transaction is not null && !await ParticipantCheckoutFence.TryTransactionAsync(owner, participantId, ct))
            return false;
        return !await owner.BankPayments.AsNoTracking().AnyAsync(row => row.ParticipantId == participantId, ct)
            && !await owner.Payments.AsNoTracking().AnyAsync(row => row.ParticipantId == participantId, ct)
            && !await owner.CheckoutJobs.AsNoTracking().AnyAsync(row => row.ParticipantId == participantId, ct);
    }
}
