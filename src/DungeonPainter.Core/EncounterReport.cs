using System.Text;

namespace DungeonPainter.Core;

/// <summary>Lista de encontros por sala, para o mestre.</summary>
public static class EncounterReport
{
    public static string Render(Dungeon dungeon, IReadOnlyList<Encounter> encounters)
    {
        var byRoom = encounters.ToDictionary(e => e.RoomNumber);
        var sb = new StringBuilder("Encontros (colunas e linhas contadas a partir de 1, do canto superior esquerdo)\n");

        for (var i = 0; i < dungeon.Rooms.Count; i++)
        {
            var room = dungeon.Rooms[i];
            var isEntrance = room.Contains(dungeon.Entrance);
            var isExit = room.Contains(dungeon.Exit);

            sb.Append($"\nSala {i + 1}: colunas {room.X + 1}-{room.Right + 1}, linhas {room.Y + 1}-{room.Bottom + 1}");
            if (isEntrance) sb.Append(" [entrada]");
            if (isExit) sb.Append(" [saída]");
            sb.Append('\n');

            if (!byRoom.TryGetValue(i + 1, out var encounter))
            {
                sb.Append("  sem encontro\n");
                continue;
            }

            // Criaturas iguais viram uma linha só, com a posição de cada uma.
            foreach (var same in encounter.Creatures.GroupBy(c => (c.Token.DisplayName, c.Token.Footprint)))
            {
                var (name, footprint) = same.Key;
                sb.Append("  ");
                if (encounter.IsBoss) sb.Append("CHEFE: ");
                sb.Append($"{same.Count()}x {name}");
                if (footprint > 1) sb.Append($" ({footprint}x{footprint})");
                sb.Append(" em ");
                sb.AppendJoin(", ", same.Select(c => $"(col {c.X + 1}, lin {c.Y + 1})"));
                sb.Append('\n');
            }
            sb.Append($"  grupo: {encounter.Creatures[0].Token.GroupPath}\n");
        }

        return sb.ToString();
    }
}
