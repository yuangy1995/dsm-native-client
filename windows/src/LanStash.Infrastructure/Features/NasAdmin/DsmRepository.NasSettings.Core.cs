using System.Globalization;
using System.Text.Json.Nodes;
using LanStash.Domain;

namespace LanStash.Infrastructure;

public sealed partial class DsmRepository
{
    NasSettingsWriteAvailability INasSettingsRepository.WriteAvailability => NasSettingsWriteAvailability;

    private NasSettingsWriteAvailability NasSettingsWriteAvailability => new(
        CanSaveDDNS: _nasServiceSessionVerified && _nasServiceAdministrator && DdnsWriteCapability() is not null,
        CanSaveFileService: _nasServiceSessionVerified && _nasServiceAdministrator &&
            FileServiceReadGroups.Any(group => FileServiceCapability(group) is not null),
        CanSaveTerminal: _nasServiceSessionVerified && _nasServiceAdministrator && NasServiceCapability(NasServiceSettingsKind.Terminal) is not null,
        CanSaveProxy: _nasServiceSessionVerified && _nasServiceAdministrator && NasServiceCapability(NasServiceSettingsKind.Proxy) is not null,
        CanSaveNetwork: _nasServiceSessionVerified && _nasServiceAdministrator && EthernetCapability() is not null,
        CanSaveRegion: _nasServiceSessionVerified && _nasServiceAdministrator && RegionCapability() is not null,
        CanSaveSecurity: _nasServiceSessionVerified && _nasServiceAdministrator &&
            (SecurityCapability("SYNO.Core.Security.AutoBlock", 1) is not null || SecurityCapability("SYNO.Core.Security.DoS", 2) is not null ||
                SecurityCapability("SYNO.Core.Security.Firewall.Conf", 1) is not null || SecurityCapability("SYNO.Core.Security.Firewall", 1) is not null),
        CanSaveHardware: _nasServiceSessionVerified && _nasServiceAdministrator && HardwareReadGroups.Any(group => SecurityCapability(group.Api, 1) is not null),
        CanSaveFTP: false,
        CanSaveSFTP: false,
        CanSaveSSDP: false,
        CanSaveBonjour: false,
        CanSaveTimeMachine: false,
        CanSaveUPS: false,
        CanPowerAction: _nasServiceSessionVerified && _nasServiceAdministrator && PowerCapability() is not null,
        CanPackageControl: _nasServiceSessionVerified && _nasServiceAdministrator && SecurityCapability("SYNO.Core.Package", 2) is not null &&
            (SecurityCapability("SYNO.Core.Package.Control", 1) is not null || SecurityCapability("SYNO.Core.Package.Uninstallation", 1) is not null),
        CanAccountDelete: _nasServiceSessionVerified && _nasServiceAdministrator && DirectoryCapability(NasDirectoryKind.User) is not null,
        CanGroupDelete: _nasServiceSessionVerified && _nasServiceAdministrator && DirectoryCapability(NasDirectoryKind.Group) is not null,
        CanConnectionDisconnect: _nasServiceSessionVerified && _nasServiceAdministrator && ConnectionCapability() is not null,
        CanDiskTest: _nasServiceSessionVerified && _nasServiceAdministrator &&
            SecurityCapability("SYNO.Storage.CGI.Storage", 1) is not null && SecurityCapability("SYNO.Core.Storage.Disk", 1) is not null)
    {
        CanSaveRemoteAccess = _nasServiceSessionVerified && _nasServiceAdministrator &&
            (RemoteAccessCapability(NasRemoteAccessParts.Relay) is not null || RemoteAccessCapability(NasRemoteAccessParts.Router) is not null),
        CanSaveZram = _nasServiceSessionVerified && _nasServiceAdministrator && SecurityCapability("SYNO.Core.Hardware.ZRAM", 1) is not null &&
            SecurityCapability("SYNO.Core.Hardware.NeedReboot", 1) is not null,
        CanSavePowerSchedule = AllowsPowerScheduleChanges && _nasServiceSessionVerified && _nasServiceAdministrator &&
            SecurityCapability("SYNO.Core.Hardware.PowerSchedule", 1) is not null,
    };

    private static MutationResult UnsupportedResult(string operation) =>
        new(1, MutationResultStatus.Unsupported, operation, submitted: false,
            requiresRefresh: false, new MutationResultCounts(0, 1, 0),
            MutationErrorCategory.Unsupported, diagnosticTag: $"{operation.ToLowerInvariant()}.unsupported");

    private static MutationResult CancelledBeforeSubmissionResult(string operation) =>
        new(1, MutationResultStatus.CancelledBeforeSubmission, operation, submitted: false,
            requiresRefresh: false, new MutationResultCounts(0, 0, 0),
            diagnosticTag: $"{operation.ToLowerInvariant()}.cancelled");

    private static MutationResult CancellationRequestedAfterSubmissionResult(string operation) =>
        new(1, MutationResultStatus.CancellationRequestedAfterSubmission, operation,
            submitted: true, requiresRefresh: true,
            new MutationResultCounts(0, 0, 1),
            MutationErrorCategory.Network, diagnosticTag: $"{operation.ToLowerInvariant()}.cancelled-after-submit");

    private static MutationResult ConfirmedSuccessResult(string operation) =>
        new(1, MutationResultStatus.ConfirmedSuccess, operation, submitted: true,
            requiresRefresh: false, new MutationResultCounts(1, 0, 0));

    private static MutationResult ConfirmedFailureResult(
        string operation, MutationErrorCategory category, string diagnosticTag) =>
        new(1, MutationResultStatus.ConfirmedFailure, operation, submitted: true,
            requiresRefresh: false, new MutationResultCounts(0, 1, 0),
            category, diagnosticTag: diagnosticTag);

    private static MutationResult SubmittedButUnverifiedResult(string operation) =>
        new(1, MutationResultStatus.SubmittedButUnverified, operation, submitted: true,
            requiresRefresh: true, new MutationResultCounts(0, 0, 1),
            MutationErrorCategory.Server, diagnosticTag: $"{operation.ToLowerInvariant()}.unverified");
}
