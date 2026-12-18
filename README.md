# UE3 Harness

Ferramentas C# para identificar pacotes Unreal Engine 3, conferir tabelas, encontrar objetos e converter dados de textura, malha e áudio sem abrir o jogo. Use uma instalação local ou uma pasta de pacotes que você tenha autorização para analisar.

**Uma mesma consulta funciona entre projetos compatíveis.** O índice registra o pacote, o nome qualificado, a classe, o ID de exportação, os limites do registro no pacote expandido e os hashes SHA-256. Nenhum arquivo de jogo acompanha o projeto.

## Começar

Use o SDK .NET 9 ou posterior com o runtime .NET 9. Não há dependências de Python, de um editor ou de bibliotecas nativas de compressão. Execute os comandos na raiz deste repositório. As variáveis de caminho recebem diretórios absolutos. Escolha uma pasta de trabalho fora dos dados de origem. Quando houver Sweet Storage, atribua a reserva retornada pelo serviço a $work.

~~~powershell
$env:TEMP = $env:TMP = $env:TMPDIR = $work
$sdk = "$work\sdk"
dotnet build Ue3Harness.slnx -m:1 -c Release --artifacts-path $sdk --disable-build-servers
dotnet "$sdk\bin\Ue3Tests\release\Ue3Tests.dll" "$work\testes"
$cli = "$sdk\bin\Ue3Harness\release\ue3-harness.dll"
dotnet $cli --help
~~~

Os testes criam apenas dados sintéticos dentro de uma pasta nova. Use um novo caminho de testes a cada execução.

## Procurar uma textura

~~~powershell
dotnet $cli descobrir --raiz $instalacao --limite 4
dotnet $cli sondar --raiz $pacotes --arquivo '*.upk' --limite 4
dotnet $cli versoes --raiz $pacotes --arquivo '*.upk'
dotnet $cli conferir --raiz $pacotes --arquivo '*.upk' --saida "$work\conferencia.json"
dotnet $cli resumo --relatorio "$work\conferencia.json"
dotnet $cli indice --raiz $pacotes --arquivo '*.upk' --destino $indice
dotnet $cli classes --indice $indice --classe 'Texture*'
dotnet $cli unreal --indice $indice --classe Texture2D --nome '*wall*' --limite 5 --saida "$work\paredes.json"
dotnet $cli unreal --indice $indice --pacote 'Maps/Example.upk' --id 1 --raiz $pacotes
~~~

A máscara de arquivo delimita explicitamente a cobertura e se aplica ao caminho relativo, usando barras normais. Para conferir todos os arquivos de uma árvore composta apenas de pacotes, omita a máscara. O programa bloqueia a conclusão do índice se algum arquivo selecionado falhar. Use outro diretório para uma origem nova. Consulte apenas índices com manifesto íntegro.

Em uma pasta mista, **descobrir** lê até oito bytes de cada arquivo. Agrupa resultados por extensão e assinatura. Uma contagem zero pode indicar outro formato ou uma camada externa de compressão. **versoes** lê a versão ainda que o layout seja desconhecido. **cabecalhos** mede gerações e compressão. **conferir** expande, confere limites e referências, calcula hashes e registra as falhas por arquivo.

O comando **indice** verifica e reutiliza um índice da mesma origem. **classes** mostra os totais do manifesto. **unreal** verifica as partições consultadas e aceita os critérios combinados abaixo. Use **comparar --indice $indice --outro $segundoIndice** para validar hashes de todas as partições, fontes e totais por classe entre produtores independentes.

| Opção | O que verifica |
| --- | --- |
| --classe | Nome de classe do objeto |
| --nome | Nome local sem os pais |
| --caminho | Nome qualificado com os pais |
| --pacote | Caminho relativo do pacote |
| --id | ID positivo, local ao pacote |
| --sha256 | Prefixo hexadecimal de 8 a 64 dígitos do hash do registro |
| --raiz | Na consulta, valida tamanho e hash dos pacotes originais selecionados |

Os filtros de texto aceitam * e ? e ignoram diferenças de caixa. A opção --limite reduz apenas as linhas mostradas. O relatório opcional --saida preserva todos os resultados em um arquivo novo. O tamanho de um registro Texture2D pode ser menor que a textura, que pode usar blocos externos. Uma localização no índice não prova a decodificação dos pixels.

## Ler e converter objetos

Escolha o pacote e o identificador local a partir do índice. Os números abaixo exemplificam objetos diferentes. O programa lê os dados em memória. Os relatórios são para uso local e podem conter nomes, caminhos e propriedades.

~~~powershell
dotnet $cli propriedades --raiz $pacotes --arquivo 'Maps/Example.upk' --id 17 --inicio 4 --bytes 0 --saida "$work\campos.json"
dotnet $cli textura --raiz $pacotes --indice $indice --nome '*wall*' --externos '*.tfc' --saida "$work\texturas.json"
dotnet $cli resumo --relatorio "$work\texturas.json"
dotnet $cli malha --raiz $pacotes --arquivo 'Maps/Example.upk' --id 89 --saida "$work\geometria.json"
dotnet $cli malha --raiz $pacotes --arquivo 'Maps/Example.upk' --classe SkeletalMesh --saida "$work\esqueletos.json"
dotnet $cli malha --raiz $pacotes --arquivo 'Maps/Example.upk' --classe AnimSet --saida "$work\canais.json"
dotnet $cli som --raiz $pacotes --arquivo 'Maps/Example.upk' --id 123 --saida "$work\audio.json"
dotnet $cli som --raiz $pacotes --arquivo 'Maps/Example.upk' --id 123 --decoder ffmpeg --saida "$work\pcm.json"
~~~

**Propriedades.** Informe o deslocamento inicial relativo à exportação segundo a classe e a versão comprovadas. Quatro bytes são um exemplo. O leitor preserva os nomes nativos, índices, repetições, ordem, intervalos, estruturas opacas e o restante do objeto. Em C#, use `PropertyPackage.ReadTagged(id, inicio)`. `ExportName(id)` fornece o par FName. `Names[...Index]` recupera a string base sem adivinhar um sufixo. A opção `--bytes 0` omite a prévia hexadecimal dos valores. A consulta `palavras --expandir auto --id 17` mostra inteiros limitados à mesma exportação.

**Textura.** `TexturePackage.Read(id)` identifica os níveis disponíveis e a origem do bloco. `Decode` retorna RGBA8 sem redimensionar ou corrigir gama. O comando escolhe a maior área disponível ou exige o nível indicado por `--mip`. Para dados externos indique a máscara de cache ou de pacotes no mesmo diretório raiz. A busca exige uma fonte única e verifica seu hash. Um bloco externo ausente, uma textura vazia ou um nível descartado solicitado explicitamente ficam no diagnóstico.

Os formatos cobertos são DXT1, DXT3, DXT5, BC5, A8R8G8B8, G8 e V8U8. Em BC5 o resultado guarda dois canais em R e G. Em [V8U8](https://learn.microsoft.com/en-us/windows/win32/direct3d9/d3dformat) conserva os bits originais dos dois componentes com sinal. Nos dois casos B vale zero e A vale 255. Reconstruir uma normal exige conhecer o material.

**Malha.** `StaticMeshPackage.Read(id).RenderLod0` expõe posições, atributos, UVs, seções e índices primários no espaço original. Mantém vértices sem índice e a ordem dos triângulos. O relatório separa a quantidade total do prefixo usado pelos índices, registra hashes dos canais e indica quantos bytes permanecem opacos. Outros LODs, a colisão e as caudas nativas continuam acessíveis como bytes.

**Esqueleto e canais.** Com `--classe SkeletalMesh`, a consulta valida o esqueleto de referência, o primeiro LOD, as paletas de ossos por trecho, os índices e os pesos inteiros. `SkeletalMeshPackage.Read(id)` fornece os dados na ordem original e conserva o export integral. Os offsets são relativos ao export. O registro `childCountDifferences` mostra onde o número de filhos declarado diverge das ligações de parentesco. O leitor mantém ambos. Uma tabela de materiais vazia pode acompanhar seções com índice 255. A aplicação decide como tratar esse caso.

Use `--classe AnimSet` para obter a ordem e os pares FName dos canais originais. A API correspondente é `SkeletalMeshPackage.ReadTrackNames(id)`. O leitor preserva a ordem e os sufixos. A associação aos ossos, a conversão de coordenadas e o uso dos canais ficam com o consumidor. Essa consulta não decodifica curvas de animação ou LODs posteriores.

**Som.** `SoundPackage.Read(id)` usa o bloco PC embutido de SoundNodeWave e verifica o fluxo Ogg/Vorbis, incluindo CRC, sequência de páginas, canais e frequência. A biblioteca não inicia processos. A conversão opcional para PCM s16le usa um FFmpeg já instalado, explicitamente selecionado por `--decoder`. Por padrão conserva canais e frequência. Para alterar a saída, use `--rate` e `--channels`. O relatório inclui os hashes do decodificador e das amostras. O limite por som é de 128 MiB de PCM e 120 segundos de processo. A operação não reproduz o áudio.

### Identificar uma variante

O comando **sondar** examina no máximo 64 KiB de cada arquivo e agrupa candidatos pelo formato do cabeçalho. Ele confere os limites das tabelas, a posição das gerações e os tamanhos declarados. Uma posição alternativa indica uma hipótese de layout. A sondagem não habilita o leitor e não abre os objetos. Use **conferir** para validar as tabelas e os intervalos dos objetos de uma variante implementada.

Para comparar trechos de um cabeçalho use **palavras** com um único arquivo, início de 0 a 1 MiB e tamanho de 4 a 4.096 bytes em múltiplos de quatro. O resultado mostra os bytes em hexadecimal e inteiros little-endian. Por padrão a consulta lê o arquivo físico. Com **--expandir auto** o leitor seleciona a variante pela versão e a consulta usa os endereços lógicos descomprimidos.

~~~powershell
dotnet $cli palavras --raiz $pacotes --arquivo 'Maps/Example.pkg' --inicio 8 --bytes 24
dotnet $cli palavras --raiz $pacotes --arquivo 'Maps/Example.pkg' --expandir auto --lzo '*.pkg'
dotnet $cli conferir --raiz $pacotes --arquivo '*.pkg' --lzo '*.pkg' --saida "$work\pacotes.json"
dotnet $cli resumo --relatorio "$work\pacotes.json"
~~~

**resumo** aceita relatórios de **conferir** e **textura**. Valida totais, identidades e dimensões disponíveis. Na conferência de pacotes, soma bytes físicos e expandidos em campos separados. Nas texturas, distingue referências de imagens com o mesmo hash RGBA e dimensões, informa formatos, dados externos e grupos de falhas. Mantém o código de saída de uma leitura parcial ou vazia. Para voltar a verificar a origem, rode a operação em uma nova saída.

## Instalações locais da Steam

~~~powershell
dotnet $cli steam --nome 'Example*|Sample*'
dotnet $cli steam --raiz $pastaSteam --app 100,200
~~~

Informe os IDs quando conhecidos para abrir apenas os manifestos relevantes. A consulta usa as bibliotecas locais configuradas no cliente. Não consulta contas, prova de compra ou licenças. O resultado mostra pasta, estado local informado pelo manifesto e contadores de download quando disponíveis. Uma instalação incompleta precisa terminar antes da validação de conteúdo.

## Versões e limites

| Capacidade | Cobertura |
| --- | --- |
| Assinatura e versão | Prefixo Unreal em little-endian e big-endian |
| Tabelas little-endian | 490/9, 490/10, 536/43, 576/21, 631/19, 727/75, 737/22, 740/26, 801/30 e 887/41 |
| Propriedades e Texture2D | 490/9, 490/10, 536/43, 576/21, 727/75, 740/26, 801/30 e 887/41. Há objetos sem pixels ou sem dados suficientes |
| StaticMesh, SkeletalMesh, AnimSet e SoundNodeWave | 490/9, nos layouts descritos acima. SkeletalMesh usa índices de 16 bits e vértices de GPU de 40 bytes |
| Cabeçalho estendido | Gerações após os campos adicionais em 631/19, 737/22, 740/26, 801/30 e 887/41. Os três últimos incluem um diretório de alocações |
| Variações das tabelas | Lista de pacotes adicionais em 536 e 576. Mapa de componentes por exportação em 490 e 536. Cabeçalho e sufixos variáveis de exportação em 727. Nomes de um byte e UTF-16 |
| Compressão interna | Sem compressão ou blocos LZO1X de 128 KiB nos layouts verificados |
| Camada externa LZMA | --lzma '*.comp' exige LZMA-alone com tamanho explícito em cada arquivo da máscara |
| Camada externa LZO | --lzo '*.pkg' procura a assinatura e o tamanho de bloco de 128 KiB antes de abrir uma sequência externa. Aceita arquivos sem essa camada na mesma pasta. A assinatura interna também precisa ser válida |
| Limites por pacote | 512 MiB de entrada ou expansão LZO, 256 MiB de expansão LZMA. As duas máscaras devem ser disjuntas |
| Diretórios sem imagem | Em 727/75, 740/26 e 887/41, diretórios vazios só são aceitos nos limites e sufixos comprovados. Nenhuma imagem é sintetizada. O resumo distingue ausência de níveis disponíveis, contagem inválida e propriedades sem dados nativos |
| Não coberto | Decodificação universal de propriedades e recursos, conteúdo cifrado e execução do jogo |

O par de versões é necessário, mas pode haver variantes de serialização distintas com a mesma numeração. As validações estruturais continuam obrigatórias. Para acrescentar uma variante, implemente IPackageLayout com critérios de aceitação precisos e registre o leitor em PackageLayouts. A seleção falha se nenhum ou mais de um leitor corresponder. Adicione uma amostra sintética independente e testes para limites, nomes, referências, truncamento e uma versão vizinha que deve falhar. Compare o novo índice com uma referência verificada antes de declarar compatibilidade.

As consultas devolvem 0 em sucesso, 1 em argumento ou formato inválido ou falha de integridade, 2 em leitura parcial ou comparação divergente e 3 quando não há ocorrências. Mantenha dados de origem, índices e relatórios privados fora do Git.
