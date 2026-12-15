using System.Buffers.Binary;
using System.Numerics;
using System.Text;
using Lumina.Excel;
using Lumina.Excel.Sheets;

namespace MinionMirage;

internal sealed class StandingPoseCatalog
{
    internal const string LoadTablePath = "chara/xls/animation/papLoadTable.plt";
    private const string Common = "bt_common";
    private const int HeaderSize = 16;
    private const int PackRecordSize = 12;
    private const int BodyRecordSize = 168;
    private const int RedirectRecordSize = 8;
    private const uint WildcardFlag = 0x400;
    private static readonly uint[] StandingEmoteRows = [91, 92, 107, 108, 218, 219];

    private readonly byte[] table;
    private readonly Func<string, bool> fileExists;
    private readonly Pose[] poses;
    private readonly int packCount;
    private readonly int bodyStart;
    private readonly int redirectStart;
    private readonly int directories;
    private readonly int names;

    internal StandingPoseCatalog(ExcelSheet<Emote> emotes, byte[] table, Func<string, bool> fileExists)
    {
        this.table = table;
        this.fileExists = fileExists;
        packCount = Read16(0);
        bodyStart = HeaderSize + packCount * PackRecordSize;
        redirectStart = bodyStart + Read16(2) * BodyRecordSize;
        directories = checked((int)Read32(8));
        names = checked((int)Read32(12));
        if (redirectStart > directories || directories >= names || names >= table.Length
            || ReadName(directories) != Common)
            throw new InvalidDataException("Unexpected PAP load table layout.");

        var available = new List<Pose>(StandingEmoteRows.Length);
        foreach (var rowId in StandingEmoteRows)
        {
            if (!emotes.TryGetRow(rowId, out var emote) || emote.EmoteMode.RowId != 0
                || emote.ActionTimeline[0].ValueNullable is not { RowId: > 0 and <= ushort.MaxValue, Stance: 0, Pause: true } timeline)
                continue;

            var key = timeline.Key.ExtractText();
            if (key.Length > 0 && fileExists($"chara/action/{key}.tmb"))
                available.Add(new Pose((ushort)timeline.RowId, key, FindPack(key)));
        }

        poses = available.ToArray();
    }

    internal ushort[] GetPoses(uint model, ushort animationSet)
    {
        var body = FindBody(model, animationSet);
        return poses.Where(pose => fileExists(GetPackPath(model, animationSet, body, pose)))
            .Select(pose => pose.Timeline).ToArray();
    }

    private int FindPack(string key)
    {
        for (var index = 0; index < packCount; index++)
        {
            var record = HeaderSize + index * PackRecordSize;
            if (Read32(record + 4) != 0) // bt_common starts at offset zero in the directory block.
                continue;

            var name = ReadName(checked(names + (int)Read32(record + 8)));
            if (key == name || ((Read32(record) & WildcardFlag) != 0 && name.EndsWith('*')
                && key.AsSpan().StartsWith(name.AsSpan(0, name.Length - 1), StringComparison.Ordinal)))
                return index;
        }

        return -1;
    }

    private int FindBody(uint model, ushort animationSet)
    {
        for (var body = bodyStart; body < redirectStart; body += BodyRecordSize)
            if (Read32(body) == model && Read16(body + 4) == animationSet)
                return body;

        return -1;
    }

    private string GetPackPath(uint model, ushort animationSet, int body, Pose pose)
    {
        var directory = Common;
        if (body >= 0 && pose.PackIndex >= 0)
        {
            // The game stores a bit for each group of four packs. Set bits consume four redirect records.
            var word = pose.PackIndex / 256;
            var mask = 1ul << ((pose.PackIndex / 4) % 64);
            var bitset = body + 8;
            var bits = Read64(bitset + word * sizeof(ulong));
            if ((bits & mask) != 0)
            {
                var groupRank = BitOperations.PopCount(bits & (mask - 1));
                for (var previousWord = 0; previousWord < word; previousWord++)
                    groupRank += BitOperations.PopCount(Read64(bitset + previousWord * sizeof(ulong)));

                var redirectIndex = 4 * (Read16(body + 6) + groupRank) + pose.PackIndex % 4;
                var redirect = redirectStart + redirectIndex * RedirectRecordSize;
                if (redirect + RedirectRecordSize > directories)
                    throw new InvalidDataException("PAP redirect is outside the redirect table.");

                model = Read32(redirect);
                animationSet = Read16(redirect + 4);
                directory = ReadName(directories + Read16(redirect + 6));
            }
        }

        var modelFolder = (model >> 16) switch
        {
            0 => "human/c",
            1 => "monster/m",
            2 => "demihuman/d",
            3 => "weapon/w",
            _ => throw new InvalidDataException("Unknown PAP model kind."),
        };
        return $"chara/{modelFolder}{model & 0xFFFF:D4}/animation/a{animationSet:D4}/{directory}/{pose.Key}.pap";
    }

    private ushort Read16(int offset) => BinaryPrimitives.ReadUInt16LittleEndian(table.AsSpan(offset));
    private uint Read32(int offset) => BinaryPrimitives.ReadUInt32LittleEndian(table.AsSpan(offset));
    private ulong Read64(int offset) => BinaryPrimitives.ReadUInt64LittleEndian(table.AsSpan(offset));

    private string ReadName(int offset)
    {
        var bytes = table.AsSpan(offset);
        return Encoding.ASCII.GetString(bytes[..bytes.IndexOf((byte)0)]);
    }

    private sealed record Pose(ushort Timeline, string Key, int PackIndex);
}
