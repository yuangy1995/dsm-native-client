using LanStash.App.Features.Files;
using LanStash.App.Features.Files.Preview;
using LanStash.App.Features.Transfers;
using LanStash.App.Platform.Office;
using LanStash.App.Views;
using LanStash.Domain;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace LanStash.App.ViewModels;

internal sealed class SmokeOfficeRepository(string state) : IFilePreviewRepository, IFileBrowserDataSource
{
    public Guid ProfileId { get; init; } = SmokeActivityProbe.Profile;
    public byte[] Bytes = Encoding.UTF8.GetBytes("Synthetic office document");
    public FileItem Item => new("/sample/Quarterly plan.docx", "Quarterly plan.docx", false,
        state == "preview-large" ? FilePreviewClassifier.DocumentPreviewByteLimit + 1 : state == "preview-empty" ? 0 : Bytes.Length,
        DateTimeOffset.UnixEpoch, null, false, false);
    public readonly TaskCompletionSource RangeRelease = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public FileMD5Availability MD5Availability => new(false);
    public Task<FilePage> LoadPageAsync(string path, int offset, int limit, FileListOptions options, CancellationToken token) => Task.FromResult(new FilePage([Item], 1, 0));
    public FileTextEditAvailability GetTextEditAvailability() => new(false, false, []);
    public Task<string> FormatTextContentAsync(string text, TextFormatKind kind, CancellationToken token = default) => Task.FromResult(text);
    public Task<string> CalculateMD5Async(string path, CancellationToken token = default) => Task.FromResult(Convert.ToHexString(MD5.HashData(Bytes)));
    public async Task<FileRangeReadResult> ReadFileRangeResultAsync(string path, long offset, long length, string? version = null, long? total = null, CancellationToken token = default)
    {
        if (state == "preview-loading") await RangeRelease.Task.WaitAsync(token);
        var slice = Bytes.AsSpan((int)offset, (int)Math.Min(length, Bytes.Length - offset)).ToArray();
        return new(206, offset, length, offset, slice.Length, Bytes.Length, slice.Length, slice, "\"synthetic-office-v1\"", true);
    }
}

internal static partial class SmokeSnapshot
{
    private static async Task SaveOfficeAsync(FrameworkElement root)
    {
        if (root is not Frame { Content: ShellPage shell }) throw new InvalidOperationException("缺少合成 Shell。");
        var state = Environment.GetEnvironmentVariable("LANSTASH_SMOKE_STATE") ?? "preview-missing";
        var repo = new SmokeOfficeRepository(state);
        using var browser = new FileBrowserViewModel(repo);
        using var transfers = new ForegroundTransferCoordinator();
        transfers.ActivateProfile(repo.ProfileId.ToString());
        using var picker = new WindowsTransferPickerService(new SmokeRepository(), transfers, new WindowsTransferSavePicker(() => null), new SmokeFileUploadPicker([]));
        using var page = new FilesPage(browser, repo, repo.ProfileId.ToString(), picker);
        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        ((Frame)shell.FindName("ContentFrame")).Content = page;
        var pane = (FilePreviewPane)page.FindName("PreviewPane");
        var preview = (FilePreviewViewModel)typeof(FilesPage).GetField("_previewViewModel", flags)!.GetValue(page)!;
        var verified = false;
        Task? opening = null;
        async Task Wait(Func<bool> predicate)
        { for (var i = 0; i < 160 && !predicate(); i++) await Task.Delay(30); if (!predicate()) throw new InvalidOperationException("Office 原生场景未达到预期状态。"); }
        try
        {
            await Wait(() => browser.Items.Count == 1);
            ((GridView)page.FindName("FileGrid")).SelectedItem = browser.Items[0];
            opening = (Task)typeof(FilesPage).GetMethod("OpenPreviewAsync", flags)!.Invoke(page, [browser.Items[0]])!;
            if (state != "preview-loading") await opening;
            await Wait(() => pane.Visibility == Visibility.Visible);
            await Task.Delay(120);
            if (state == "preview-loading")
            {
                if (preview.Snapshot.Phase != FilePreviewPhase.Preparing || ((FrameworkElement)pane.FindName("PreparingState")).Visibility != Visibility.Visible)
                    throw new InvalidOperationException("文档准备状态没有显示。");
            }
            else if (state is "preview-empty" or "preview-large")
            {
                if (preview.Snapshot.Phase != FilePreviewPhase.DetailsOnly || preview.Snapshot.UnavailableReason !=
                    (state == "preview-empty" ? FilePreviewUnavailableReason.Empty : FilePreviewUnavailableReason.TooLarge))
                    throw new InvalidOperationException("文档限制状态错误。");
            }
            else
            {
                if (preview.Snapshot.Phase != FilePreviewPhase.Ready || ((FrameworkElement)pane.FindName("OfficePreviewPanel")).Visibility != Visibility.Visible)
                    throw new InvalidOperationException("文档没有进入原生预览呈现阶段。");
                var expected = Localization.LocalizationService.Current.Get(state == "preview-failed" ? "OfficePreviewFailedTitle" : "OfficePreviewMissingTitle");
                if (state != "preview-ready" && ((TextBlock)pane.FindName("OfficePreviewFallbackTitle")).Text != expected)
                    throw new InvalidOperationException("文档预览降级原因不正确。");
            }
            if (state == "preview-ready") VerifyOfficeFrameInterop();
            await Task.Delay(120);
            await WriteSnapshotAsync(page, markComplete: false);
            verified = true;
        }
        finally
        {
            repo.RangeRelease.TrySetResult();
            if (opening is not null) await opening;
            await pane.CloseAsync();
            await preview.CloseAsync();
            page.Dispose();
            if (verified) MarkSnapshotComplete();
        }
    }

    private static void VerifyOfficeFrameInterop()
    {
        var frameType = typeof(WindowsOfficePreviewHost).GetNestedType("PreviewFrame", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic)!;
        var instance = Activator.CreateInstance(frameType, System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance,
            null, [(nint)1, (Action<int>)(_ => { })], null)!;
        var unknown = Marshal.GetIUnknownForObject(instance);
        try
        {
            foreach (var value in new[] { "fec87aaf-35f9-447a-adb7-20234491401a", "00000114-0000-0000-C000-000000000046" })
            {
                var iid = Guid.Parse(value); var result = Marshal.QueryInterface(unknown, in iid, out var pointer);
                if (result != 0 || pointer == 0) throw new InvalidOperationException("系统预览宿主不能提供键盘接口。");
                Marshal.Release(pointer);
            }
        }
        finally { Marshal.Release(unknown); }
    }
}
