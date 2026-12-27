using System.Globalization;

namespace helengine.demake.unreal3.Harness;

/// @brief Report every selected wave, including waves without subtitle data, to permit coverage checks.
internal static class SubtitleQuery {
    /// @brief Inspect one package with an explicit prefix. Retain rejected wave IDs and mark partial reports incomplete.
    internal static int Run(Options options) {
        string root = Path.GetFullPath(options.Need("--raiz"));
        string mask = options.Need("--arquivo");
        if (!int.TryParse(options.Need("--inicio"), NumberStyles.None, CultureInfo.InvariantCulture, out int start)) {
            throw new ArgumentException("Informe o deslocamento relativo da primeira propriedade em --inicio.");
        }
        if (PackageFiles.List(root, mask) is not [string file]) {
            throw new ArgumentException("Selecione exatamente um pacote.");
        }
        byte[] source = PackageFiles.Read(Path.Combine(root, file));
        string digest = PackageTable.Hash(source);
        PropertyPackage package = new(file, Inspect.Package(options, file, source));
        using Results results = new(options, "legendas");
        int examined = 0;
        foreach (PackageTable.Export wave in package.Table.Exports) {
            if (wave.Kind != "SoundNodeWave") continue;
            examined++;
            WaveSubtitles data;
            try {
                data = WaveSubtitleReader.Read(package, wave.Id, start);
            } catch (Exception error) when (error is InvalidDataException or OverflowException) {
                results.Failed($"{file} #{wave.Id} inicio={start} {error.Message}");
                continue;
            }
            results.Hit(new {
                package = file, sourceSha256 = digest, version = package.Version.ToString(),
                wave.Id, path = package.Table.ObjectPath(wave.Id), wave.Sha256, startOffset = start, data
            }, $"{file} #{wave.Id} falas={data.Subtitles?.Length ?? 0} variantes={data.LocalizedSubtitles?.Length ?? 0}");
        }
        return results.Complete(examined, root);
    }
}
