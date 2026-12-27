using System.Text;

namespace helengine.demake.unreal3.Harness;

/// @brief Inspect movie timing sidecars independently of package support and localization availability.
internal static class MovieSubtitleQuery {
    /// @brief Emit one complete track per valid file. Report any rejected file and mark the batch incomplete.
    internal static int Run(Options options) {
        string root = Path.GetFullPath(options.Need("--raiz"));
        string[] files = PackageFiles.List(root, options.Need("--arquivo"));
        using Results results = new(options, "legendas-filmes");
        foreach (string file in files) {
            byte[] source;
            MovieSubtitleTrack track;
            try {
                source = PackageFiles.Read(Path.Combine(root, file));
                track = MovieSubtitleTrack.Read(source);
            } catch (Exception error) when (error is InvalidDataException or DecoderFallbackException) {
                results.Failed($"{file} {error.Message}");
                continue;
            }
            results.Hit(new {file, sourceSha256 = PackageTable.Hash(source), track},
                $"{file} escala={track.Scale} intervalos={track.Intervals.Length}");
        }
        return results.Complete(files.Length, root);
    }
}
