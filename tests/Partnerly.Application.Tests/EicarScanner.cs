using System.Text;

namespace Partnerly.Application.Tests;

/// <summary>
/// The test antivirus: content containing the EICAR test string is "infected", everything else is clean. Set
/// <see cref="Available"/> to false to simulate clamd being down (files must then stay pending).
/// </summary>
public sealed class EicarScanner : IMalwareScanner
{
    public const string Eicar = @"X5O!P%@AP[4\PZX54(P^)7CC)7}$EICAR-STANDARD-ANTIVIRUS-TEST-FILE!$H+H*";
    public bool Available { get; set; } = true;

    public async Task<ScanResult> ScanAsync(Stream content, CancellationToken cancellationToken = default)
    {
        if (!Available) return new ScanResult(ScanVerdict.Unavailable);
        using var copy = new MemoryStream();
        await content.CopyToAsync(copy, cancellationToken);
        return Encoding.ASCII.GetString(copy.ToArray()).Contains("EICAR-STANDARD-ANTIVIRUS-TEST-FILE", StringComparison.Ordinal)
            ? new ScanResult(ScanVerdict.Infected, "Eicar-Test-Signature")
            : new ScanResult(ScanVerdict.Clean);
    }
}
