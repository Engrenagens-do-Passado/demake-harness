# UE3 Harness

Ferramentas C# para identificar pacotes Unreal, conferir tabelas de Unreal Engine 3 e encontrar objetos sem abrir o jogo. Use uma instalação local ou uma pasta de pacotes que você tenha autorização para analisar.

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

### Identificar uma variante

O comando **sondar** examina no máximo 64 KiB de cada arquivo e agrupa candidatos pelo formato do cabeçalho. Ele confere os limites das tabelas, a posição das gerações e os tamanhos declarados. Uma posição alternativa indica uma hipótese de layout. A sondagem não habilita o leitor e não abre os objetos. Use **conferir** para validar as tabelas e os intervalos dos objetos de uma variante implementada.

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
| Tabelas little-endian | UE3 490 com revisões 9 e 10, UE3 536 com revisão 43 e UE3 576 com revisão 21 |
| Variações das tabelas | Lista de pacotes adicionais, com nomes curtos ou UTF-16, em 536 e 576. Mapa de componentes por exportação em 490 e 536 |
| Compressão interna | Sem compressão ou blocos LZO1X de 128 KiB nos layouts verificados |
| Camada externa opcional | LZMA-alone com tamanho explícito. Use --lzma '*.comp' nos comandos de leitura e indexação quando esse formato for conhecido |
| Limites por pacote | 512 MiB de entrada ou expansão interna, 256 MiB na camada externa |
| Não coberto | Decodificação universal de propriedades e recursos, conteúdo cifrado e execução do jogo |

O par de versões é necessário, mas pode haver variantes de serialização distintas com a mesma numeração. As validações estruturais continuam obrigatórias. Para acrescentar uma variante, implemente IPackageLayout com critérios de aceitação precisos e registre o leitor em PackageLayouts. A seleção falha se nenhum ou mais de um leitor corresponder. Adicione uma amostra sintética independente e testes para limites, nomes, referências, truncamento e uma versão vizinha que deve falhar. Compare o novo índice com uma referência verificada antes de declarar compatibilidade.

As consultas devolvem 0 em sucesso, 1 em argumento ou formato inválido ou falha de integridade, 2 em leitura parcial ou comparação divergente e 3 quando não há ocorrências. Mantenha dados de origem, índices e relatórios privados fora do Git.
