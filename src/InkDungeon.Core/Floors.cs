namespace InkDungeon.Core;

/// <summary>
/// Vários andares num desenho só. O objeto é sempre o andar à vista; os outros vão junto, guardados como texto,
/// na ordem de baixo para cima. Assim salvar, copiar e desfazer levam o prédio inteiro sem saber de andares.
/// </summary>
public sealed partial class FreeSketch
{
    public const int MaxFloors = 12;

    private readonly List<string> _otherFloors = [];

    /// <summary>A posição do andar à vista, de 0 (o de baixo).</summary>
    public int FloorIndex { get; private set; }

    public int FloorCount => _otherFloors.Count + 1;

    public static string FloorName(int index) => index == 0 ? "Térreo" : $"{index}º andar";

    /// <summary>Todos os andares em texto, de baixo para cima, cada um sem os outros.</summary>
    private List<string> AllFloors()
    {
        var floors = new List<string>(_otherFloors);
        var alone = Clone();
        alone._otherFloors.Clear();
        alone.FloorIndex = 0;
        floors.Insert(FloorIndex, alone.ToJson());
        return floors;
    }

    private static FreeSketch Activate(List<string> floors, int index)
    {
        var active = FromJson(floors[index]);
        active._otherFloors.AddRange(floors.Where((_, i) => i != index));
        active.FloorIndex = index;
        return active;
    }

    /// <summary>O mesmo prédio com outro andar à vista.</summary>
    public FreeSketch SwitchFloor(int index) =>
        index == FloorIndex || index < 0 || index >= FloorCount ? this : Activate(AllFloors(), index);

    /// <summary>Um andar novo logo acima do que está à vista, já escolhido.</summary>
    /// <param name="sameWalls">Com o mesmo contorno, salas e paredes (sem os objetos).</param>
    public FreeSketch AddFloor(bool sameWalls)
    {
        if (FloorCount >= MaxFloors) return this;
        var blank = new FreeSketch(Width, Height) { Seed = Seed, HexGrid = HexGrid, Lighting = Lighting };
        if (sameWalls) blank._shapes.AddRange(_shapes);
        var floors = AllFloors();
        floors.Insert(FloorIndex + 1, blank.ToJson());
        return Activate(floors, FloorIndex + 1);
    }

    /// <summary>Tira o andar à vista; fica o de baixo dele (ou o novo térreo).</summary>
    public FreeSketch RemoveFloor()
    {
        if (FloorCount == 1) return this;
        var floors = AllFloors();
        floors.RemoveAt(FloorIndex);
        return Activate(floors, Math.Max(0, FloorIndex - 1));
    }

    // Um andar que não abre fica de fora; um andar dentro de outro é ignorado.
    private void LoadFloors(List<string>? others, int index)
    {
        foreach (var text in others ?? [])
        {
            if (text is null || _otherFloors.Count >= MaxFloors - 1) continue;
            try
            {
                var floor = FromJson(text, nested: true);
                _otherFloors.Add(floor.ToJson());
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // O resto do desenho continua valendo.
            }
        }
        FloorIndex = Math.Clamp(index, 0, _otherFloors.Count);
    }
}
