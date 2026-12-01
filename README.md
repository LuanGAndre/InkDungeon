# Ink Dungeon

> **Todos os direitos reservados. Não é permitido copiar, modificar, usar ou distribuir este projeto** sem autorização por escrito do autor. Veja a [LICENSE](LICENSE).

Editor de mapas de masmorra desenhados à mão livre, em C# (.NET 8), para Windows. Você desenha em cores à esquerda e vê o mapa com a arte à direita.

![Demonstração do Ink Dungeon](docs/ink-dungeon-demo.gif)

## O que faz

- **Sala** e **Corredor** pintam como no Paint, por onde o mouse passa. **Quadrado** e **Círculo** saem perfeitos num arraste (com **Shift**, retângulo e oval).
- **Objetos se ajustam:** a porta se encaixa nas paredes, barras viram cerca, baús juntos viram tesouro e poças vizinhas se unem.
- **Plantas e cidade:** pincéis de vaso, arbusto, flores, árvore, flâmula, bandeirinhas, fonte, barraca e outros; há os terrenos **Cidade** e **Jardim**.
- **Biblioteca inteira:** toda imagem da biblioteca tem pincel; os grupos “Biblioteca” usam os nomes das pastas, em inglês, e ficam fora do Mobiliar.
- **Acervo:** mais de mil pincéis por tema nos grupos “Acervo” (use a busca); cada um sorteia entre as imagens da mesma família.
- **Terreno por área:** o botão direito numa sala ou num corredor abre as opções de terreno só dali (inclusive **Esgoto**, com canal de água).
- **Salas com seções:** o botão direito numa sala sem móveis tem **Dividir em seções**: paredes por dentro, em arranjo sorteado e com passagens, e ela continua uma sala só. O pincel **Parede** (W) risca uma parede onde você quiser (com **Shift**, reta). **Tirar as paredes internas** devolve a sala inteira.
- **Gerar mapa** sorteia masmorras, cavernas, catacumbas, templos, fortalezas, tavernas e ruínas.
- **Vila:** o terreno **Vila** (ou o formato **Vila ou cidade**) gera ruas, praça e casas mobiliadas, com porta para a rua; mapas maiores viram cidade.
- **Mobiliar** põe móveis nas salas conforme o ambiente (taverna, porão, cripta, templo, caverna...), que segue o terreno ou é escolhido na página Gerador.
- **Contorno na prévia:** paredes retas (construção) ou irregulares (caverna), sem mudar o desenho.
- Salva o desenho (`.inkdungeon.json`) e exporta o mapa em PNG.

## Atalhos

| Tecla | Ação |
|---|---|
| R, C, B | Sala, Corredor, Borracha |
| Q, O | Quadrado, Círculo |
| W | Parede por dentro da sala |
| P, T, E, S | Porta, Baú, Entrada, Saída |
| 1, 2, 3, 5 | Largura do pincel |
| [ e ], Ctrl+Roda | Diminuir e aumentar o pincel |
| Shift+Clique, Shift+Arrastar | Linha reta desde o último traço; traço deitado ou em pé |
| Botão direito | Num objeto, apaga; no chão livre, abre o menu da sala: mobiliar, limpar e terreno |
| Ctrl+Z, Ctrl+Y | Desfazer, refazer |
| Ctrl+G, Ctrl+E | Gerar mapa, exportar PNG |
| F1 | Todos os atalhos |

## Código

- `src/InkDungeon.Core`: geometria, peças, gerador e renderização (SkiaSharp).
- `src/InkDungeon.App`: aplicativo Windows Forms.
- `src/InkDungeon.Cli`: console.
- `tests/InkDungeon.Tests`: xUnit; rodam sem a arte.

## Arte

Arte da **Forgotten Adventures — https://www.forgotten-adventures.net/**. Ela não faz parte do repositório, é só para **uso pessoal** e não pode ser redistribuída.

## Licença

(c) 2026 LuanGAndre. Todos os direitos reservados: não é código aberto. Veja a [LICENSE](LICENSE).
