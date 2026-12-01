using InkDungeon.Core.Generation;

namespace InkDungeon.App;

/// <summary>Um formato do mapa aleatório. <paramref name="Style"/> null = o do terreno escolhido.</summary>
internal sealed record MapFormat(string Name, LayoutStyle? Style, string Description);

/// <summary>Os formatos, como aparecem no gerador e no botão "Gerar mapa".</summary>
internal static class MapFormats
{
    public const string Automatic = "Automático (pelo terreno)";

    public static IReadOnlyList<MapFormat> All { get; } =
    [
        new(Automatic, null, "Segue o tipo de terreno escolhido na página Visual."),
        new("Masmorra", LayoutStyle.Dungeon, "Salas variadas ligadas por corredores, com atalhos."),
        new("Caverna", LayoutStyle.Cave, "Câmaras irregulares e túneis tortos, sem portas."),
        new("Catacumbas", LayoutStyle.Crypt, "Rotunda, galerias estreitas e pequenas criptas."),
        new("Templo", LayoutStyle.Temple, "Planta simétrica: vestíbulo, nave com colunas e santuário."),
        new("Fortaleza", LayoutStyle.Fortress, "Muralha com torres e pátio. Pede 30 x 30 quadrados ou mais."),
        new("Casa ou taverna", LayoutStyle.Building, "Um prédio de paredes finas, com salão, quartos e portas."),
        new("Vila ou cidade", LayoutStyle.Village, "Ruas, praça e casas. Mapas maiores viram cidade. Pede 24 x 24 ou mais."),
        new("Ruínas", LayoutStyle.Ruins, "Uma masmorra com paredes desmoronadas e mais atalhos entre as salas."),
    ];

    public static MapFormat Named(string? name) => All.FirstOrDefault(f => f.Name == name) ?? All[0];

    public static string NameOf(LayoutStyle style) => All.FirstOrDefault(f => f.Style == style)?.Name ?? style.ToString();
}
