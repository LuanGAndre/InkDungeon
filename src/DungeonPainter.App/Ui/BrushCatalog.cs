using DungeonPainter.Core;

namespace DungeonPainter.App;

/// <summary>Os pincéis de armadilha nos grupos de <see cref="MapCatalog.TrapGroups"/>.</summary>
internal static class BrushCatalog
{
    private const string Others = "other";

    /// <summary>Todos os tipos, na ordem dos grupos.</summary>
    public static IReadOnlyList<string> AllKinds { get; } =
    [
        .. MapCatalog.TrapGroups.SelectMany(g => g.Kinds)
            .Concat(MapCatalog.Traps.Select(t => t.Name))
            .Distinct(),
    ];

    /// <summary>Os grupos com os tipos pedidos; um tipo sem grupo vai para "Outros".</summary>
    public static IReadOnlyList<MapCatalog.TrapGroup> Arrange(IReadOnlyCollection<string> kinds)
    {
        var groups = MapCatalog.TrapGroups
            .Select(g => g with { Kinds = g.Kinds.Where(kinds.Contains).ToList() })
            .Where(g => g.Kinds.Count > 0)
            .ToList();
        var left = kinds.Except(MapCatalog.TrapGroups.SelectMany(g => g.Kinds)).ToList();
        if (left.Count > 0) groups.Add(new MapCatalog.TrapGroup(Others, "Outros", "", left));
        return groups;
    }

    public static MapCatalog.TrapGroup? GroupOf(string kind) =>
        MapCatalog.TrapGroups.FirstOrDefault(g => g.Kinds.Contains(kind));
}
