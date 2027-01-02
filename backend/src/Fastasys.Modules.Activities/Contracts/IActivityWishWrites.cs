using System.Data.Common;

namespace Fastasys.ApiService.Modules.Activities.Contracts;

public interface IActivityWishWrites
{
    Task ReplaceReviewedAsync(int participantId, IReadOnlyCollection<ReviewedActivityWish> reviewed,
        IReadOnlySet<int> offeredScheduleIds, IReadOnlyList<ActivitySignupWish> wanted, DbTransaction? transaction, CancellationToken ct);
    Task ReplaceReviewedGroupsAsync(int participantId, IReadOnlyCollection<ReviewedJuniorGroupWish> reviewed,
        IReadOnlySet<int> offeredGroupIds, IReadOnlyList<JuniorGroupWish> wanted, DbTransaction? transaction, CancellationToken ct);
    Task ReplaceAsync(int participantId, IReadOnlyCollection<ReviewedActivityWish> reviewed, IReadOnlyList<ActivitySignupWish> choices, DbTransaction? transaction, CancellationToken ct = default);
    Task UpdateAsync(int participantId, ReviewedActivityWish source, ActivitySignupWish target, DbTransaction? transaction, CancellationToken ct = default);
    Task UpdatePrioritiesAsync(int participantId, IReadOnlyList<ActivitySignupWish> choices, CancellationToken ct = default);
    Task DeleteAsync(int participantId, ReviewedActivityWish key, CancellationToken ct = default);
    Task RemoveParticipantAsync(int participantId, DbTransaction? transaction, CancellationToken ct);
}
