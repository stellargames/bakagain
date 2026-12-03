namespace ResourceExtractor;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ResourceExtraction.Aseprite;
using ResourceExtraction.Providers;

/// <summary><c>--export-creature &lt;game dir&gt; &lt;SET|n|all&gt; &lt;out dir&gt; [--rgba]</c>: original creatures as
/// Aseprite packages (TASK-1166). <c>--rgba</c> may stand anywhere after the command; any failure (an unknown set, invalid data,
/// an unwritable directory) is its message and the usage, exit code 1, never a stack trace.</summary>
public static class ExportCreatureCommand {
    public const string Usage = "usage: --export-creature <game dir> <SET|n|all> <out dir> [--rgba | --by-reference]";

    /// <param name="export">(game dir, set or number, out dir, rgba, by-reference) to the package directories written.</param>
    public static int Run(string[] args, TextWriter output, TextWriter error,
        Func<string, string, string, bool, bool, IReadOnlyList<string>>? export = null) {
        export ??= (game, set, outDir, rgba, byRef) => CreatureExporter.Export(new GeneralResourceProvider(game), set, outDir, rgba, byRef);
        string[] rest = args.Skip(1).ToArray();
        bool rgba = rest.Contains("--rgba"), byRef = rest.Contains("--by-reference");
        string[] positional = rest.Where(a => a != "--rgba" && a != "--by-reference").ToArray();
        if (positional.Length < 3 || (rgba && byRef)) {
            error.WriteLine(Usage);
            return 1;
        }
        try {
            foreach (string dir in export(positional[0], positional[1], positional[2], rgba, byRef)) {
                output.WriteLine($"[EXPORT] {dir}");
            }
            return 0;
        } catch (Exception e) {
            error.WriteLine(e.Message);
            error.WriteLine(Usage);
            return 1;
        }
    }
}
