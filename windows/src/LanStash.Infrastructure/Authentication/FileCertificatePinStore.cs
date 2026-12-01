using LanStash.Domain;

namespace LanStash.Infrastructure;

public sealed class FileCertificatePinStore(string directory) : ICertificatePinStore
{
    private readonly string _directory = string.IsNullOrWhiteSpace(directory)
        ? throw new ArgumentException("certificate.invalid_store", nameof(directory))
        : Path.GetFullPath(directory);

    public async Task<CertificateFingerprint?> LoadAsync(
        Guid profileId,
        CancellationToken cancellationToken = default)
    {
        var path = PinPath(profileId);
        if (!File.Exists(path))
        {
            return null;
        }
        var value = await File.ReadAllTextAsync(path, cancellationToken)
            .ConfigureAwait(false);
        return new CertificateFingerprint(value.Trim());
    }

    public async Task SaveAsync(
        Guid profileId,
        CertificateFingerprint fingerprint,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(fingerprint);
        await AtomicTextFile.WriteAllTextAsync(
            PinPath(profileId),
            fingerprint.Sha256,
            cancellationToken).ConfigureAwait(false);
    }

    public Task RemoveAsync(
        Guid profileId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        File.Delete(PinPath(profileId));
        return Task.CompletedTask;
    }

    private string PinPath(Guid profileId) =>
        Path.Combine(_directory, $"{profileId:N}.sha256");
}
