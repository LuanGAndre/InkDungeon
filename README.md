# Masmorra

Gerador de masmorras procedural em C# (.NET 8). Gera o mapa a partir de uma semente, mostra em texto no terminal e exporta um battlemap em PNG. Com a arte da Forgotten Adventures, desenha paredes e pisos de verdade e povoa as salas com criaturas.

## Configuração

Os caminhos da sua máquina ficam no arquivo `.env`, que não vai para o repositório. Copie `.env.example` para `.env` e ajuste:

```
MASMORRA_ART_DIR=C:\caminho\para\FA Studio
```

O app e o programa de linha de comando leem esse arquivo ao abrir. Uma variável já definida no sistema vale mais que a do arquivo. No app, a pasta da arte também pode ser escolhida na página **Mapa**, e a escolha fica lembrada.

## Aplicativo com prévia (Windows)

```bash
dotnet run --project src/Masmorra.App
```

A tela de **desenho** e a **prévia** com a arte ficam lado a lado. A janela gera só o mapa, sem criaturas. Nada é gravado até salvar o desenho ou clicar em **Exportar PNG**, e o PNG é exatamente a imagem da prévia (se ela estiver atrasada, o programa espera a nova antes de gravar).

### A janela

- **Barra do topo:** Novo, Abrir (a setinha tem **Recuperar desenho anterior**), **Salvar** (o desenho, para editar depois; Salvar como na setinha), Desfazer, Refazer e **Gerar mapa** (a setinha escolhe o formato e a mobília) e **Mobiliar** (põe móveis nas salas do desenho atual; as que já têm móveis ficam como estão). À direita: **Painel** (esconde a coluna), **Desenho / Lado a lado / Prévia**, **Outra janela** (a prévia em outra janela ou monitor, com os mesmos atalhos), Ajuda e **Exportar PNG**.
- **Coluna da esquerda,** com quatro páginas:
  - **Pincéis:** a largura e, numa lista só, todos os pincéis em grupos que se recolhem (chão, objetos, cercas e grades, poças e áreas, marcas, fossos, mecanismos e marcadores). A explicação do pincel aparece embaixo.
  - **Visual:** tipo de terreno, parede e cor, pisos, fundo, portas, baús, a grade do mapa e a **Imagem própria** (qualquer PNG vira uma armadilha; 200 x 200 pixels ocupam um quadrado). A lista de paredes mostra todos os modelos que existirem na pasta da arte.
  - **Gerador:** o mapa aleatório (veja abaixo) e as **armadilhas sorteadas**.
  - **Mapa:** largura, altura e pixels por quadrado, o tamanho do PNG (um mapa grande demais sai com quadrados menores, e a página avisa) e a pasta da arte.
- **Barra de status:** o que o pincel faz, onde está o mouse, o tamanho do mapa e o estado da prévia. Avisos passam por ali por uns segundos; um erro na prévia pode ser clicado para ver os detalhes.
- O título mostra o arquivo aberto, com `*` enquanto houver mudança não salva. Ao fechar, o programa lembra o desenho, as opções, a vista, a coluna, a divisória e os grupos recolhidos.
- **Nada some calado:** antes de Novo, Abrir, Gerar ou de um corte de tamanho levar embora um desenho que não está salvo, uma cópia vai para a subpasta `anteriores` das preferências (ficam as 12 últimas) e volta por **Abrir ▾ Recuperar desenho anterior**, como um desenho sem nome. Se o desenho guardado ao fechar estiver estragado ou preso por outro programa, o app avisa, mostra o arquivo salvo (quando há um) e não apaga o que não conseguiu ler. As gravações passam por um arquivo temporário, e a versão anterior fica com `.bak` no nome.

Na primeira execução o app procura a pasta `FA Studio` na área de trabalho (biblioteca em WebP) ou, em Downloads, as partes 1 e 2 do Core Mapmaking Pack em PNG; dá para indicar outra pasta. Sem a arte, use o tipo **Cores simples**. As opções e o desenho ficam em `%APPDATA%/Masmorra` (a variável de ambiente `MASMORRA_SETTINGS_DIR` troca de pasta, para experimentar sem mexer nas suas preferências).

### Desenhar

Desenhe à mão livre, sem grade e sem dizer o que está desenhando:

- **Pincel Sala:** tudo o que ele pinta é sala, sem precisar fechar o contorno; vários traços juntos formam uma sala grande. Um **contorno fechado** sai preenchido com aquele formato (um quase retangular vira retângulo), e uma **área rabiscada** também.
- **Contorno na prévia** (página Visual): **Alinhar paredes** deixa as paredes retas e na grade, para casas e tavernas; **Paredes naturais** as deixa irregulares, para cavernas. Com as duas caixas desmarcadas, sai como foi desenhado. Muda só a prévia e o PNG, não o desenho.
- **Pincel Corredor:** o traço é sempre um corredor, mesmo fechado. Se a ponta parar um pouco antes de uma sala, ela completa a ligação.

Enquanto o traço é feito, a tela mostra como ele está sendo entendido. O tremor da mão é retirado, a sobra de quem passa do começo ao fechar um contorno é cortada, e o que é quase reto fica reto. As paredes acompanham qualquer formato (o programa curva a faixa `Straight_Path` de cada modelo de parede), e portas surgem onde um corredor estreito (até 1,5 quadrado) entra numa sala, atravessadas na passagem, mesmo em paredes inclinadas ou redondas.

Riscos sobrepostos e a borracha deixam dentes, degraus e restos de piso de corredor dentro das salas. O programa conserta isso sozinho, sem achatar as curvas, sem entortar as paredes retas (ele estica ou encurta as paredes nas linhas que elas já têm; a exceção são dois riscos de corredor quase na mesma linha, que viram uma parede só) e sem nunca apagar objetos: só a borracha tira o que está na área que ela apagou.

**As peças se ajeitam como na mesa.** Os objetos pintados viram peças conforme as paredes e as vizinhas: a porta se encaixa de parede a parede no vão, barras e grades lado a lado viram uma cerca contínua que segue o desenho, baús juntos viram um baú maior ou um tesouro, poças vizinhas do mesmo tipo viram uma área só, e assim por diante. O desenho fica guardado como foi pintado; só as peças mudam.

- **Armadilhas que se unem:** as vizinhas do mesmo tipo viram uma coisa só quando se sobrepõem ou encostam. A parede separa as áreas.
  - Lava, ácido, fogo, gás venenoso, estrepes e espinhos formam uma área de contorno natural, que escorre até a parede quando sobra pouca folga e para nas portas; o fosso de espinhos fica reto, no eixo da sala. Arraste o pincel para desenhar lagos, trilhas e anéis. O raio vira um arco contínuo (um anel vira uma gaiola), e a teia toma a forma do lugar: canto, parede, corredor, porta ou uma teia grande sobre várias.
  - Os dois fossos abertos (metal e madeira) formam um buraco grande.
  - Runa mágica, explosão e rede: um grupo curto (até uns 3 quadrados) vira uma peça só, maior, que o botão direito apaga inteira; um anel de runas vira um círculo em volta; uma fileira comprida vira uma trilha de marcas separadas.
  - Os outros tipos, como besta, guilhotina e ratoeiras, continuam separados.

- **Só cores no desenho:** a tela de desenho não usa ícones. Ela mostra em cores chapadas exatamente as peças que a prévia desenha com a arte. Passe o mouse sobre uma peça para ver o nome.
- **Pincéis:** Sala, Corredor, Borracha, Porta, Baú, Entrada, Saída, um para cada armadilha e **Armadilha sorteada**, que usa em rodízio os tipos marcados na página Gerador. Dá para escolher a largura dos pincéis de chão e da borracha.
- **Fantasma:** com um pincel de objeto, antes de clicar a tela mostra, esmaecido, como vai ficar: a porta se encaixando, a cerca se ligando, o tesouro crescendo (o X vermelho marca o que sairia do lugar). Uma porta que ficaria solta aparece com a borda vermelha. Clicando com o fantasma à vista, sai o que ele mostra, inclusive o tipo sorteado.
- **Arrastar** um pincel de armadilha pinta uma fileira, que conta como uma coisa só (é o que faz uma cerca seguir o desenho). Arrastando, o pincel não derruba portas, baús nem móveis por onde passa. A entrada e a saída só mudam de lugar, sem apagar nada no caminho.
- **Botão direito:** apaga o que está sob o mouse, com qualquer pincel; o contorno vermelho mostra o quê antes do clique. Numa cerca ou num tesouro sai só o objeto mais perto (a mira mostra qual), e a porta automática sai de vez, sem voltar. No vazio, um clique não faz nada. Arrastando num lugar vazio com Sala, Corredor ou Borracha, ele apaga o chão; com a Borracha, o clique também apaga.
- **Zoom e posição:** a roda do mouse aproxima no ponto do mouse; o botão do meio, Espaço + arrastar ou a ferramenta **Mover** arrastam a tela; **Ajustar** (ou Home) volta ao mapa inteiro. **Grade** mostra linhas de um quadrado só como referência.
- **Ctrl+Z** desfaz (inclusive abrir, criar e gerar um mapa, voltando junto a semente e o arquivo), **Ctrl+Y** refaz e **Esc** desiste do traço.
- **Salvar** guarda um arquivo editável (`.masmorra.json`), com a semente junto: ele abre sempre com as mesmas peças sorteadas. Desenhos da versão em grade abrem convertidos.

### Mapa aleatório

**Gerar novo mapa** (ou **Ctrl+G**) preenche a tela com um mapa sorteado, que dá para alterar. Cada vez usa uma semente nova; **Gerar de novo com esta semente** repete a mesma. O **Formato do mapa** pode ser Masmorra, Caverna, Catacumbas, Templo, Fortaleza, Casa ou taverna ou Ruínas; no automático, segue o tipo de terreno (um formato que não caiba no tamanho é trocado por um parecido, com aviso). **Mobiliar as salas** põe móveis que dá para apagar um a um. A mesma página tem o tamanho das áreas, os corredores extras e as chances de armadilha e de baú, e **Escolher os tipos…** define as armadilhas sorteadas, usadas pelo gerador e pelo pincel Sorteada. Com a arte e nenhum tipo marcado, o mapa sai sem armadilhas; nas cores simples, com o X vermelho.

### Atalhos

| Teclas | O que faz |
|---|---|
| Ctrl+N, Ctrl+O, Ctrl+S, Ctrl+Shift+S | Novo, abrir, salvar, salvar como |
| Ctrl+E, Ctrl+G | Exportar PNG, gerar um mapa novo |
| Ctrl+Z, Ctrl+Y (ou Ctrl+Shift+Z) | Desfazer, refazer |
| R, C, B, P, T, E, S | Sala, Corredor, Borracha, Porta, Baú, Entrada, Saída |
| A, H, G | Último pincel de armadilha, ferramenta Mover (de novo, volta), grade de referência |
| 1, 2, 3, 5 | Largura do corredor ou da borracha |
| Setas, Home | Mover a tela (Shift anda mais), mapa inteiro |
| Ctrl+0, Ctrl++, Ctrl+− | Ajustar, aproximar, afastar (a prévia, se o mouse estiver nela) |
| Ctrl+1, Ctrl+2, Ctrl+3 | Só o desenho, lado a lado, só a prévia |
| F1, F4, F5, F6 | Atalhos, mostrar a coluna, atualizar a prévia, prévia em outra janela |

Letras, Ctrl+Z e Ctrl+Y não valem enquanto o cursor está numa caixa de texto, de número ou numa lista suspensa; passar o mouse sobre o desenho tira o foco de uma lista já fechada, e as letras voltam a escolher pincéis.

## Linha de comando

```bash
dotnet run --project src/Masmorra.Cli -- --seed 42
dotnet run --project src/Masmorra.Cli -- --width 80 --height 50 --leaf 8 --png mapa.png
dotnet run --project src/Masmorra.Cli -- --help
dotnet test
```

A mesma semente com as mesmas opções sempre gera o mesmo mapa, então dá para guardar só o número.

## Criaturas

```bash
dotnet run --project src/Masmorra.Cli -- --seed 42 --tokens "C:/caminho/FA_Tokens_Library_v1.15.zip" --monsters Undead
```

| Opção | O que faz |
|---|---|
| `--tokens <zip\|pasta>` | O zip da biblioteca ou a pasta onde ele foi extraído. Liga os encontros. |
| `--monsters <lista>` | Temas separados por vírgula, procurados no nome das **pastas** (`Undead,Goblinoids`). |
| `--encounters <0-1>` | Chance de encontro em cada sala (padrão: 0.6). |

Com `--tokens`, cada célula do PNG tem 64 pixels (mude com `--cell`) e o terminal mostra a lista de encontros por sala, para o mestre.

Regras dos encontros:

- A sala da entrada fica vazia.
- Cada outra sala pode receber de 1 a 4 criaturas da mesma pasta, sobre piso livre e com a área inteira dentro da sala.
- A sala da saída sempre tem um chefe: a maior criatura que couber. Com `--encounters 0` não há nenhum encontro.
- A mesma semente com os mesmos tokens e opções gera os mesmos encontros, e eles não mudam o mapa.

Sem `--monsters`, entram as pastas `Adversaries` e `Creatures`, sem as montarias. Para usar o que fica de fora, cite a pasta no tema: `NPCs`, `Adventurers/Elves` ou `Mounts`. Gargantuanos e criaturas subaquáticas nunca entram.

## Paredes, pisos e objetos

```bash
dotnet run --project src/Masmorra.Cli -- --seed 42 --tileset tileset.fa.json
```

`tileset.fa.json` já vem pronto para a biblioteca em WebP: ele usa a pasta da variável `MASMORRA_ART_DIR` (veja **Configuração**). O arquivo guarda só caminhos.

- Em `Wall`, `image` é a rocha de fundo (`shade` a escurece, de 0 a 1) e `straight`, `corner` e `cross` são as peças de parede. `straight` vem deitada e `corner` liga a direita com a parte de baixo; as outras posições são rotações.
- Em `Floor` e `Corridor`, `image` é uma textura que se repete.
- Em `Door`, `Entrance`, `Exit`, `Treasure` e `Trap`, `image` é o objeto desenhado sobre o piso. A porta vem deitada.
- `pixelsPerCell` diz a escala da arte: 200 nos pacotes de mapa (os tokens usam 400).
- O que faltar é desenhado em cor chapada, com um aviso. Sem as três peças, as paredes ficam chapadas.

As paredes ficam sobre as linhas da grade, entre o piso e a rocha, então todo quadrado de piso continua inteiro. Com `--tileset`, cada célula do PNG tem 64 pixels.

## Arte

Os tokens e a arte de mapa são da **Forgotten Adventures — https://www.forgotten-adventures.net/**

A arte não faz parte deste projeto. Cada pessoa baixa os pacotes por conta própria e informa os caminhos em `--tokens` e `--tileset`. Ela é gratuita só para **uso pessoal** e não pode ser redistribuída: não copie os arquivos para o repositório nem para a saída da compilação. O programa lê tudo na hora, direto do zip ou da pasta. O `.gitignore` deixa de fora as pastas de arte e todos os mapas gerados.

## Estrutura

- `src/Masmorra.Core`: a biblioteca, sem entrada nem saída no console. A única dependência é o [SkiaSharp](https://github.com/mono/SkiaSharp), para abrir, reduzir e gravar imagens.
  - `Dungeon.cs`: a grade de células, as salas e a busca de distâncias.
  - `DungeonGenerator.cs`: o algoritmo (BSP, salas, corredores, portas, entrada, saída, tesouros, armadilhas).
  - `AsciiRenderer.cs`: saída em texto.
  - `PngRenderer.cs`: desenho do battlemap em cores chapadas e dos tokens.
  - `Tileset.cs` e `TilesetPainter.cs`: a configuração do tileset e o desenho do terreno com ela.
  - `TokenInfo.cs` e `TokenNameParser.cs`: os metadados lidos do nome de cada arquivo.
  - `TokenLibrary.cs`: índice dos tokens no zip ou na pasta.
  - `TokenPool.cs`: quais tokens podem aparecer, por tema.
  - `EncounterGenerator.cs` e `EncounterReport.cs`: sorteio dos encontros e a lista para o mestre.
  - `MapCatalog.cs`: os tipos de terreno e as opções de arte do aplicativo.
  - `FreeSketch.cs` e `StrokeRecognizer.cs`: o desenho livre e como cada traço é entendido.
  - `GeometryBuilder.cs`, `ContourCleanup.cs`, `OutlineKinds.cs` e `GridOutline.cs`: o chão a partir das formas, com o conserto dos contornos e dos pisos.
  - `FloorMap.cs`, `OpeningFinder.cs`, `SpatialIndex.cs`, `Contours.cs` e `Vec2.cs`: perguntas sobre o chão (paredes, vãos de porta, passagens, linha de visão, o que cabe onde), em células.
  - `DrawingRenderer.cs` e `WallStrip.cs`: pintura do desenho, com a parede curvada pelo contorno.
  - `ArtBrush.cs`: carrega e carimba a arte.
  - `Placement/`: o motor de encaixe, que transforma os objetos pintados em peças (as mesmas na tela de desenho e na prévia).
  - `Generation/`: o gerador de mapas aleatórios que devolve um desenho.
  - `MapBuilder.cs`: gera o mapa completo em memória.
- `src/Masmorra.App`: o aplicativo Windows Forms: a janela (`MainForm*.cs` e a pasta `Ui/`), a tela de desenho (`SketchEditor*.cs`, com as regras do mouse em `CanvasRules.cs` e a pintura em cores em `CanvasPainter.cs`, testadas junto com o Core) e a prévia (`MapView.cs`).
- `src/Masmorra.Cli`: o app de console.
- `tests/Masmorra.Tests`: testes com xUnit. Usam nomes e imagens falsos, então rodam sem a arte.

## Como o algoritmo funciona

1. Divide o mapa em pedaços cada vez menores (árvore BSP) até o tamanho mínimo.
2. Coloca uma sala de tamanho aleatório dentro de cada pedaço.
3. Liga os pedaços irmãos com corredores em L, subindo a árvore, o que garante que tudo fica conectado. Se os dois formatos de L criassem uma passagem com duas células de largura, procura um desvio (A*).
4. Sorteia alguns corredores extras para criar caminhos alternativos.
5. Põe portas onde um corredor entra numa sala, a entrada numa sala aleatória e a saída na sala mais distante dela. Num mapa com uma sala só, a saída fica no ponto dela mais distante da entrada.
6. Espalha tesouros nas salas e armadilhas nos corredores.

## Tamanho das criaturas

Na arte da Forgotten Adventures, 400 pixels equivalem a uma célula, e o tamanho desenhado vem da própria imagem. A área ocupada vem do nome do arquivo: `Large` é 2x2, `Huge` é 3x3 e o resto é 1x1. Com `ScaleNNN`, a arte passa da área ocupada e fica centrada nela.

## Próximos passos

- Salas temáticas (covil, santuário, depósito) com descrição gerada.
- Portas trancadas e chaves, com a chave sempre antes da porta.
- Tabela de encontros por nível de desafio do grupo.
- Outros algoritmos: cavernas por autômato celular, labirintos.
- Exportar para VTT (Foundry, Roll20) e uma interface web em Blazor.
