using System.Text;
using Unreal3.Harness;

namespace Unreal3.Cli;

public static class Program {
    public static int Main(string[] args) {
        Console.OutputEncoding = new UTF8Encoding(false);
        try {
            return args.FirstOrDefault() switch {
                "malha" => MeshQuery.Run(new Options(args,"--raiz","--arquivo","--id","--nome","--classe","--saida","--limite","--lzo","--lzma")),
                "som" => SoundQuery.Run(new Options(args,"--raiz","--arquivo","--id","--nome","--saida","--limite","--decoder","--rate","--channels","--lzo","--lzma")),
                "resumo" => ReportSummary.Run(new Options(args,"--relatorio")),
                "propriedades" => PropertyQuery.Run(new Options(args,"--raiz","--arquivo","--id","--inicio","--bytes","--saida","--limite","--lzo","--lzma")),
                "textura" => TextureQuery.Run(new Options(args,"--raiz","--arquivo","--indice","--id","--nome","--mip","--externos",
                    "--limite","--saida","--lzo","--lzma")),
                "palavras" => HeaderWords.Run(new Options(args,"--raiz","--arquivo","--inicio","--bytes","--saida","--limite","--expandir","--lzo","--lzma","--id")),
                "--help" or "-h" or "ajuda" => Help(),
                "sondar" => LayoutProbe.Run(new Options(args,"--raiz","--arquivo","--saida","--limite")),
                "descobrir" => Discover.Run(new Options(args,"--raiz","--arquivo","--saida","--limite")),
                "steam" => SteamInstallations.Run(new Options(args,"--raiz","--nome","--app","--saida","--limite")),
                "versoes" => Inspect.Versions(new Options(args,"--raiz","--arquivo","--saida","--limite","--lzma","--lzo")),
                "cabecalhos" or "conferir" => Inspect.Check(new Options(args,"--raiz","--arquivo","--saida","--limite","--lzma","--lzo"),args[0]=="cabecalhos"),
                "indice" => UnrealIndex.Direct(new Options(args,"--raiz","--destino","--arquivo","--lzma","--lzo")),
                "comparar" => UnrealIndex.Compare(new Options(args,"--indice","--outro","--saida","--limite")),
                "classes" => UnrealIndex.Classes(new Options(args,"--indice","--classe","--saida","--limite")),
                "unreal" => UnrealIndex.Query(new Options(args,"--indice","--classe","--nome","--pacote","--caminho","--id",
                    "--sha256","--raiz","--limite","--saida")),
                _ => throw new ArgumentException("Operação desconhecida. Use ue3-harness --help.")
            };
        } catch (Exception error) {
            Console.Error.WriteLine(error.Message);
            return 1;
        }
    }

    static int Help() {
        Console.WriteLine("""
            UE3 Harness
            steam       --app 100,200 | --nome 'Nome*|Outro*' [--raiz <Steam>]
            descobrir   --raiz <pasta mista> [--arquivo '*.upk']
            sondar      --raiz <pacotes> [--arquivo '*.upk']
            palavras    --raiz <pacotes> --arquivo <um pacote> [--inicio 0] [--bytes 128]
                        [--expandir auto [--id 1]] [--lzma '*.comp'] [--lzo '*.pkg']
            resumo      --relatorio <conferencia.json>
            malha       --raiz <pacotes> --arquivo <pacote> [--id 1] [--classe StaticMesh|SkeletalMesh|AnimSet] [--nome '*'] [--lzo '*.pkg'] [--lzma '*.comp']
            som         --raiz <pacotes> --arquivo <pacote> [--id 1] [--nome '*'] [--lzo '*.pkg'] [--lzma '*.comp']
                        [--decoder <FFmpeg instalado> [--rate 44100] [--channels 2]]
            propriedades --raiz <pacotes> --arquivo <um pacote> --id <export> --inicio <offset relativo explícito>
                        [--bytes 32] [--lzo '*.pkg'] [--lzma '*.pkg'] [--saida <novo.json>]
            textura     --raiz <pacotes> [--indice <índice>] [--arquivo <pacote>] [--id 1] [--nome '*wall*'] [--mip 0]
                        [--externos '*.upk'] [--lzma '*.comp'] [--lzo '*.pkg']
            versoes     --raiz <pacotes> [--arquivo '*.upk'] [--lzma '*.comp'] [--lzo '*.pkg']
            cabecalhos  --raiz <pacotes> [--arquivo '*.upk'] [--lzma '*.comp'] [--lzo '*.pkg']
            conferir    --raiz <pacotes> [--arquivo '*.upk'] [--lzma '*.comp'] [--lzo '*.pkg']
            indice      --raiz <pacotes> --destino <índice> [--arquivo '*.upk'] [--lzma '*.comp'] [--lzo '*.pkg']
            classes     --indice <índice> [--classe 'Texture*']
            unreal      --indice <índice> [--classe Texture2D] [--nome '*wall*'] [--caminho '*Group.*']
                        [--pacote '*.upk'] [--id 1] [--sha256 <prefixo>] [--raiz <pacotes>]
            comparar    --indice <índice> --outro <segundo índice>
            Para relatórios, acrescente --limite 5 e --saida <novo.json>. O índice usa --destino.
            """);
        return 0;
    }
}
