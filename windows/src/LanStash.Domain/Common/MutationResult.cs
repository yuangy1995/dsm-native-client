using System.Text.RegularExpressions;

namespace LanStash.Domain.Common;

public enum MutationResultStatus
{
    ConfirmedSuccess,
    ConfirmedFailure,
    SubmittedButUnverified,
    PartialSuccess,
    CancelledBeforeSubmission,
    CancellationRequestedAfterSubmission,
    PermissionDenied,
    Unsupported,
}

public enum MutationErrorCategory
{
    Validation,
    Authentication,
    Permission,
    Conflict,
    Network,
    Server,
    Unsupported,
    Unknown,
}

public sealed record MutationResultCounts
{
    public int Succeeded { get; }
    public int Failed { get; }
    public int Unknown { get; }

    public MutationResultCounts(int succeeded, int failed, int unknown)
    {
        if (succeeded < 0 || failed < 0 || unknown < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(succeeded), "Counts cannot be negative.");
        }

        Succeeded = succeeded;
        Failed = failed;
        Unknown = unknown;
    }
}

/// <summary>
/// 跨端统一的显式写操作结果语义，对齐 macOS MutationResult 与契约 Schema v1。
/// 未知结果（SubmittedButUnverified）禁止自动重放，仅允许只读复查。
/// </summary>
public sealed partial record MutationResult
{
    public const int CurrentSchemaVersion = 1;

    public int SchemaVersion { get; }
    public MutationResultStatus Status { get; }
    public string Operation { get; }
    public bool Submitted { get; }
    public bool RequiresRefresh { get; }
    public MutationResultCounts Counts { get; }
    public MutationErrorCategory? ErrorCategory { get; }
    public string? LocalizationKey { get; }
    public string? DiagnosticTag { get; }

    public MutationResult(
        MutationResultStatus status,
        string operation,
        bool submitted,
        bool requiresRefresh,
        MutationResultCounts counts,
        MutationErrorCategory? errorCategory = null,
        string? localizationKey = null,
        string? diagnosticTag = null,
        int schemaVersion = CurrentSchemaVersion)
    {
        if (schemaVersion != CurrentSchemaVersion)
        {
            throw new ArgumentOutOfRangeException(nameof(schemaVersion), "Unsupported schema version.");
        }

        if (string.IsNullOrWhiteSpace(operation) || !SafeTagPattern().IsMatch(operation))
        {
            throw new ArgumentException("Invalid operation identifier.", nameof(operation));
        }

        if (localizationKey is not null && !SafeTagPattern().IsMatch(localizationKey))
        {
            throw new ArgumentException("Invalid localization key.", nameof(localizationKey));
        }

        if (diagnosticTag is not null && !SafeTagPattern().IsMatch(diagnosticTag))
        {
            throw new ArgumentException("Invalid diagnostic tag.", nameof(diagnosticTag));
        }

        ValidateState(status, submitted, requiresRefresh, counts);

        SchemaVersion = schemaVersion;
        Status = status;
        Operation = operation;
        Submitted = submitted;
        RequiresRefresh = requiresRefresh;
        Counts = counts;
        ErrorCategory = errorCategory;
        LocalizationKey = localizationKey;
        DiagnosticTag = diagnosticTag;
    }

    public bool CanSafelyRetry => Status is MutationResultStatus.CancelledBeforeSubmission or MutationResultStatus.ConfirmedFailure && !Submitted;

    public bool RequiresReadOnlyVerification => Status is MutationResultStatus.SubmittedButUnverified or MutationResultStatus.CancellationRequestedAfterSubmission;

    private static void ValidateState(
        MutationResultStatus status,
        bool submitted,
        bool requiresRefresh,
        MutationResultCounts counts)
    {
        switch (status)
        {
            case MutationResultStatus.ConfirmedSuccess:
                if (!submitted || counts.Failed != 0 || counts.Unknown != 0)
                {
                    throw new InvalidOperationException("ConfirmedSuccess requires submitted=true and zero failed/unknown counts.");
                }
                break;
            case MutationResultStatus.CancelledBeforeSubmission:
                if (submitted || requiresRefresh || counts.Succeeded != 0 || counts.Failed != 0 || counts.Unknown != 0)
                {
                    throw new InvalidOperationException("CancelledBeforeSubmission must have no submitted side effects.");
                }
                break;
            case MutationResultStatus.SubmittedButUnverified:
                if (!submitted || !requiresRefresh || counts.Unknown == 0)
                {
                    throw new InvalidOperationException("SubmittedButUnverified requires submitted=true, requiresRefresh=true, and unknown>0.");
                }
                break;
            case MutationResultStatus.PartialSuccess:
                if (!submitted || counts.Succeeded == 0 || (counts.Failed == 0 && counts.Unknown == 0))
                {
                    throw new InvalidOperationException("PartialSuccess requires both succeeded and failed/unknown counts.");
                }
                break;
            case MutationResultStatus.CancellationRequestedAfterSubmission:
                if (!submitted || !requiresRefresh)
                {
                    throw new InvalidOperationException("CancellationRequestedAfterSubmission requires submitted=true and requiresRefresh=true.");
                }
                break;
            case MutationResultStatus.PermissionDenied:
            case MutationResultStatus.Unsupported:
                if (counts.Succeeded != 0)
                {
                    throw new InvalidOperationException($"{status} cannot report succeeded items.");
                }
                break;
            case MutationResultStatus.ConfirmedFailure:
                if (counts.Succeeded != 0)
                {
                    throw new InvalidOperationException("ConfirmedFailure cannot report succeeded items.");
                }
                break;
        }
    }

    [GeneratedRegex("^[A-Za-z0-9._-]+$")]
    private static partial Regex SafeTagPattern();
}
