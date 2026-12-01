using InkDungeon.Core;

namespace InkDungeon.App;

/// <summary>O nome e a explicação de cada pincel: na caixa, na barra de status e nas dicas.</summary>
internal static class ToolTexts
{
    private static readonly Dictionary<string, string> Kinds = new()
    {
        ["Grade de ferro"] = "Arraste para fazer uma grade contínua. Num corredor, um clique fecha a passagem.",
        ["Barricada de estacas"] = "Arraste para fazer uma paliçada; as estacas apontam para o mesmo lado.",
        ["Guilhotina"] = "Peça grande: alinha-se com as paredes e com as vizinhas.",
        ["Besta"] = "Perto de uma parede (cerca de 1 quadrado), encosta nela e mira o lado livre; " +
                    "mais longe, fica onde foi posta e mira quem chega.",
        ["X vermelho (bem visível)"] = "Um X bem visível, que nunca gira nem se junta.",
        [MapCatalog.CustomTrap] = "A sua imagem; 200 x 200 pixels ocupam um quadrado.",
    };

    public static string Title(SketchTool tool, string? kind) => tool switch
    {
        SketchTool.Room => "Sala",
        SketchTool.Corridor => "Corredor",
        SketchTool.Wall => "Parede",
        SketchTool.Square => "Quadrado",
        SketchTool.Circle => "Círculo",
        SketchTool.Erase => "Borracha",
        SketchTool.Door => "Porta",
        SketchTool.Treasure => "Baú",
        SketchTool.Entrance => "Entrada",
        SketchTool.Exit => "Saída",
        SketchTool.Pan => "Mover",
        SketchTool.Prop => kind ?? "Plantas e cidade",
        _ => kind ?? "Armadilha sorteada",
    };

    public static string Tip(SketchTool tool, string? kind) => tool switch
    {
        SketchTool.Room => "Pinta sala por onde o mouse passa, como no Paint. Um clique deixa uma bolinha.",
        SketchTool.Corridor => "Pinta corredor por onde o mouse passa, como no Paint.",
        SketchTool.Wall => "Risque a parede dentro da sala. Com Shift, sai reta. Deixe um vão para a passagem.",
        SketchTool.Square => "Arraste de um canto ao outro: sai um quadrado perfeito. Com Shift, um retângulo.",
        SketchTool.Circle => "Arraste de um canto ao outro: sai um círculo perfeito. Com Shift, um oval.",
        SketchTool.Erase => "Arraste para apagar o chão. O que ficar sem chão some junto.",
        SketchTool.Door => "Clique num vão: a porta se encaixa de parede a parede.",
        SketchTool.Treasure => "Baús juntos viram um baú maior; muitos juntos, um tesouro.",
        SketchTool.Entrance or SketchTool.Exit => "Só há uma de cada. A escada se vira para a parede mais próxima.",
        SketchTool.Pan => "Arraste para mover a tela. A roda do mouse aproxima e afasta.",
        SketchTool.Prop => "Clique para pôr uma; arraste para pôr várias. Estandartes e bancos encostam na parede.",
        _ when kind is null => "Cada clique ou arraste vira um dos tipos marcados na página Gerador, em rodízio.",
        _ when Kinds.TryGetValue(kind, out var own) => own,
        _ => BrushCatalog.GroupOf(kind)?.Hint ?? "",
    };

    /// <summary>A dica da barra de status: o pincel, a explicação e o que o mouse faz.</summary>
    public static string Status(SketchTool tool, string? kind)
    {
        var mouse = tool switch
        {
            SketchTool.Pan => null,
            SketchTool.Room or SketchTool.Corridor or SketchTool.Square or SketchTool.Circle =>
                "Direito: no chão, o terreno; num objeto, apaga (arrastado no vazio, o chão).",
            SketchTool.Erase => "Direito: apaga objetos e chão.",
            _ => "Direito: no chão, o terreno; num objeto, apaga.",
        };
        string?[] parts = [$"{Title(tool, kind)}: {Tip(tool, kind)}", mouse, "Meio ou Espaço move a tela."];
        return string.Join("  ", parts.Where(p => p is not null));
    }
}
