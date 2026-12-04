namespace GameData.Resources.Credits;

using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text.Json;

/// <summary>
/// The remake's own credits, shown before the original team's (CRED.DAT is left as shipped).
/// Embedded <c>Content/credits-bakagain.json</c>, in <see cref="CreditLine"/>'s shape.
/// </summary>
public static class BakAgainCredits {
    private static IReadOnlyList<CreditLine>? s_lines;

    public static IReadOnlyList<CreditLine> Lines => s_lines ??= Read();

    private static IReadOnlyList<CreditLine> Read() {
        Assembly asm = typeof(BakAgainCredits).Assembly;
        foreach (string name in asm.GetManifestResourceNames()) {
            if (name.EndsWith("credits-bakagain.json", System.StringComparison.Ordinal)) {
                using Stream s = asm.GetManifestResourceStream(name)!;
                return JsonSerializer.Deserialize<List<CreditLine>>(s) ?? [];
            }
        }
        throw new System.InvalidOperationException("credits-bakagain.json is not embedded in GameData.");
    }
}
