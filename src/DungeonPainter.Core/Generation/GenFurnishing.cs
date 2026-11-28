namespace DungeonPainter.Core.Generation;

/// <summary>O que o gerador conta ao mobiliador: o papel e o contorno de cada sala, o eixo e os túneis.</summary>
internal static class GenFurnishing
{
    public static DecorHints Hints(Layout layout, int entranceRoom, int exitRoom) => new(
        layout.Style,
        layout.Rooms.Select(r => new DecorRoomHint(r.Id, r.Role, r.Shape, r.Parts, r.Outdoor)).ToList(),
        entranceRoom,
        exitRoom,
        layout.Axis,
        layout.Corridors.Where(c => c.Path.Count > 1)
            .Select(c => ((IReadOnlyList<Vec2>)c.Path, c.Width)).ToList());
}
