using SkiaSharp;

namespace InkDungeon.Core;

/// <summary>
/// As cores chapadas das peças. A tela de desenho e o modo sem arte usam as mesmas, então o que se
/// vê desenhando é o que o mapa simples mostra.
/// </summary>
public static class FlatPalette
{
    /// <summary>Teia e gás deixam ver o que está embaixo: a camada deles sai com esta opacidade.</summary>
    public const byte VeilAlpha = 150;

    public static readonly SKColor Edge = new(48, 36, 28);
    public static readonly SKColor Door = new(120, 74, 38); // a mesma do mapa em grade
    public static readonly SKColor DoorShade = new(86, 50, 22);
    public static readonly SKColor AutomaticDoor = new(190, 140, 96);
    public static readonly SKColor Chest = new(214, 164, 24);
    public static readonly SKColor ChestShade = new(112, 78, 20);
    public static readonly SKColor Gold = new(244, 204, 40);
    public static readonly SKColor Entrance = new(40, 170, 70);
    public static readonly SKColor Exit = new(40, 90, 220);
    public static readonly SKColor Decor = new(150, 130, 140);
    public static readonly SKColor DecorShade = new(108, 90, 100);
    public static readonly SKColor Plant = new(92, 150, 62);
    public static readonly SKColor PlantShade = new(58, 104, 42);
    public static readonly SKColor Hole = new(26, 20, 22);
    public static readonly SKColor RandomTrap = new(190, 24, 110);

    private static readonly Dictionary<string, SKColor> Traps = new(StringComparer.Ordinal)
    {
        ["Lava"] = new(232, 84, 18),
        ["Ácido"] = new(118, 184, 0),
        ["Fogo"] = new(255, 170, 0),
        ["Espinhos"] = new(94, 58, 30),
        ["Gás venenoso"] = new(150, 160, 40),
        ["Raio"] = new(0, 190, 235),
        ["Runa mágica"] = new(142, 50, 196),
        ["Explosão"] = new(45, 45, 45),
        ["Besta"] = new(0, 128, 120),
        ["Guilhotina"] = new(128, 0, 40),
        ["Barra com espinhos"] = new(78, 96, 130),
        ["Grade de ferro"] = new(0, 70, 90),
        ["Barricada de estacas"] = new(176, 122, 66),
        ["Estrepes"] = new(112, 112, 118),
        ["Teia de aranha"] = new(225, 225, 238),
        ["Planta carnívora"] = new(0, 110, 48),
        ["Rede"] = new(86, 140, 190),
        ["Covo de pesca"] = new(222, 164, 120),
        ["Ratoeira grande"] = new(176, 76, 76),
        ["Ratoeira pequena"] = new(240, 150, 165),
        ["Armadilha de caça"] = new(52, 62, 92),
        ["Armadilha enferrujada"] = new(204, 110, 90),
        ["Alçapão de madeira"] = new(150, 112, 0),
        ["Fosso aberto (metal)"] = new(22, 22, 34),
        ["Fosso aberto (madeira)"] = new(52, 30, 12),
        ["Fosso com escada"] = new(96, 70, 140),
        ["X vermelho (bem visível)"] = new(214, 20, 20),
        [MapCatalog.CustomTrap] = new(0, 230, 180),
    };

    /// <summary>A cor de um tipo de armadilha; null ou desconhecido = sorteada.</summary>
    public static SKColor Trap(string? kind) =>
        kind is not null && Traps.TryGetValue(kind, out var color) ? color : RandomTrap;

    public static SKColor Of(FlatRole role, string? kind = null) => role switch
    {
        FlatRole.Trap => Trap(kind),
        FlatRole.TrapShade => Darker(Trap(kind)),
        FlatRole.Door => Door,
        FlatRole.DoorShade => DoorShade,
        FlatRole.AutomaticDoor => AutomaticDoor,
        FlatRole.Chest => Chest,
        FlatRole.ChestShade => ChestShade,
        FlatRole.Gold => Gold,
        FlatRole.Entrance => Entrance,
        FlatRole.Exit => Exit,
        FlatRole.Decor => Decor,
        FlatRole.DecorShade => DecorShade,
        FlatRole.Plant => Plant,
        FlatRole.PlantShade => PlantShade,
        FlatRole.Hole => Hole,
        _ => RandomTrap,
    };

    private static SKColor Darker(SKColor color) => new(
        (byte)(color.Red * 3 / 5), (byte)(color.Green * 3 / 5), (byte)(color.Blue * 3 / 5), color.Alpha);
}
