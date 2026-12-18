# Demake Harness

A primeira implementação é Unreal Engine 3 no namespace `helengine.demake.unreal3`. Mantenha cada jogo com projeto, dados e imagem de disco próprios. Os READMEs publicados ficam em inglês. O gravador de controles é uma ferramenta Windows separada. Preserve a ativação explícita e o escopo da janela do jogo em foco, sem capturar outros aplicativos. Confira a CLI e a biblioteca com a suíte Ue3Tests e o gravador com GameRecorderTests.

Guarde as consultas que possam voltar a ser úteis. Procure primeiro uma operação existente. Se faltar uma busca, implemente uma única vez em C# com teste de regressão, saída curta e documentação. Prefira a execução local. Use JSON para resultados detalhados e configurações.

- Mantenha o leitor de pacotes independente de jogo, instalação, plataforma de destino e editor. O consumidor é responsável pelas convenções do jogo, pela interpretação das classes e pela autoria do conteúdo.
- Selecione a variante pela assinatura, ordem dos bytes, versão e revisão do licenciado. Separe os codecs das tabelas. Rejeite variantes incompatíveis e leitores ambíguos. Uma assinatura reconhecida não prova que o conteúdo seja interpretável.
- Aceite jogos e arquivos fornecidos pelo usuário. Preserve as entradas. Não instale, inicie ou modifique jogos para consultar os metadados. Nunca procure ou publique credenciais e dados de conta.
- Só entram no Git código, projetos, documentação e testes sintéticos. Resultados pessoais, relatórios, índices, assets, binários e pacotes ficam fora do repositório.
- Preserve alterações simultâneas e discuta decisões de arquitetura com a pessoa responsável antes de implementá-las. Explique o objetivo antes de iniciar uma nova frente e comunique falhas e limites de cobertura.
- Em ambientes gerenciados por Sweet Storage, obtenha uma reserva própria pelo MCP storage antes de criar temporários. Verifique a validade, use apenas o caminho retornado e não cancele reservas de outras pessoas. Use a reserva também para os artefatos de compilação e as amostras de teste. Informe arquivos locais com o caminho absoluto visível e copiável.
