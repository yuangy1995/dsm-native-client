namespace LanStash.Domain.Common;

/// <summary>
/// 唯一标识某台 NAS 上某个账号的一次连接代次，防止切号或重登后旧回调污染新状态。
/// </summary>
public readonly record struct WorkspaceOwner(Guid ProfileId, string Account, long Generation)
{
    public bool IsValid => ProfileId != Guid.Empty && !string.IsNullOrWhiteSpace(Account) && Generation > 0;
}

/// <summary>
/// 工作区代次租约：只要代次变更或租约被吊销，IsCurrent 立即返回 false。
/// </summary>
public sealed class WorkspaceOwnerLease
{
    private readonly Func<WorkspaceOwner?> _currentProvider;
    private int _revoked;

    public WorkspaceOwner Owner { get; }

    public WorkspaceOwnerLease(WorkspaceOwner owner, Func<WorkspaceOwner?> currentProvider)
    {
        Owner = owner;
        _currentProvider = currentProvider;
    }

    public bool IsCurrent =>
        Volatile.Read(ref _revoked) == 0 &&
        _currentProvider() is { } current &&
        current == Owner;

    public void Revoke() => Interlocked.Exchange(ref _revoked, 1);
}
