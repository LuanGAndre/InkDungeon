# Dungeon Painter

> **Todos os direitos reservados. Não é permitido copiar, modificar, usar ou distribuir este projeto** sem autorização por escrito do autor. Veja a [LICENSE](LICENSE).

Editor de mapas de masmorra desenhados à mão livre, em C# (.NET 8), para Windows. Você desenha em cores à esquerda e vê o mapa com a arte à direita.

![Demonstração do Dungeon Painter](docs/dungeon-painter-demo.gif)

## Rodar

```bash
dotnet run -c Release --project src/DungeonPainter.App
dotnet test
```

A pasta da arte vem do arquivo `.env` (modelo em `.env.example`) ou da página **Mapa** do app. Sem a arte, use o terreno **Cores simples**.

## O que faz

- **Sala** e **Corredor** são pincéis separados; a sala não precisa fechar o contorno.
- **Objetos se ajustam:** a porta se encaixa nas paredes, barras viram cerca, baús juntos viram tesouro e poças vizinhas se unem.
- **Gerar mapa** sorteia masmorras, cavernas, catacumbas, templos, fortalezas, tavernas e ruínas.
- **Mobiliar** põe móveis nas salas.
- **Contorno na prévia:** paredes retas (construção) ou irregulares (caverna), sem mudar o desenho.
- Salva o desenho (`.dungeon.json`) e exporta o mapa em PNG.

## Atalhos

| Tecla | Ação |
|---|---|
| R, C, B | Sala, Corredor, Borracha |
| P, T, E, S | Porta, Baú, Entrada, Saída |
| 1, 2, 3, 5 | Largura do pincel |
| Botão direito | Apagar |
| Ctrl+Z, Ctrl+Y | Desfazer, refazer |
| Ctrl+G, Ctrl+E | Gerar mapa, exportar PNG |
| F1 | Todos os atalhos |

## Linha de comando

```bash
dotnet run --project src/DungeonPainter.Cli -- --seed 42 --tileset tileset.fa.json
dotnet run --project src/DungeonPainter.Cli -- --help
```

## Código

- `src/DungeonPainter.Core`: geometria, peças, gerador e renderização (SkiaSharp).
- `src/DungeonPainter.App`: aplicativo Windows Forms.
- `src/DungeonPainter.Cli`: console.
- `tests/DungeonPainter.Tests`: xUnit; rodam sem a arte.

## Arte

Arte da **Forgotten Adventures — https://www.forgotten-adventures.net/**. Ela não faz parte do repositório, é só para **uso pessoal** e não pode ser redistribuída.

## Licença

(c) 2026 LuanGAndre. Todos os direitos reservados: não é código aberto. Veja a [LICENSE](LICENSE).
