using LanStash.Domain.Common;
using LanStash.Domain.Features.Files;

namespace LanStash.Application.Clipboard;

public sealed record FileClipboardPayload(
    WorkspaceOwner SourceOwner,
    IReadOnlyList<FileItem> Items,
    bool MoveSource);

/// <summary>
/// 跨目录与跨 NAS 文件剪贴板，支持 Ctrl+C / Ctrl+X / Ctrl+V 与同名冲突检测。
/// </summary>
public sealed class FileClipboardService
{
    public FileClipboardPayload? Current { get; private set; }

    public bool HasItems => Current is { Items.Count: > 0 };

    public bool IsCrossNas(Guid targetProfileId) =>
        Current is { Items.Count: > 0 } && Current.SourceOwner.ProfileId != targetProfileId;

    public void Copy(WorkspaceOwner owner, IReadOnlyList<FileItem> items)
    {
        if (items.Count == 0)
        {
            return;
        }

        Current = new FileClipboardPayload(owner, items.ToArray(), MoveSource: false);
    }

    public void Cut(WorkspaceOwner owner, IReadOnlyList<FileItem> items)
    {
        if (items.Count == 0)
        {
            return;
        }

        Current = new FileClipboardPayload(owner, items.ToArray(), MoveSource: true);
    }

    public IReadOnlyList<string> FindConflictingNames(IReadOnlyList<FileItem> destinationItems)
    {
        if (Current is null)
        {
            return [];
        }

        var existing = new HashSet<string>(destinationItems.Select(static i => i.Name), StringComparer.OrdinalIgnoreCase);
        return Current.Items
            .Where(i => existing.Contains(i.Name))
            .Select(static i => i.Name)
            .ToArray();
    }

    public void Clear() => Current = null;
}
