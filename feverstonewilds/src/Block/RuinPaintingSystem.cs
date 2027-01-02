using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace FeverstoneWilds;

public class RuinPaintingSystem : ModSystem
{
    private const string Marker = "feverstonewilds:ruinpainting";
    private const int ReplacementChancePercent = 10;
    private readonly Dictionary<int, Block[]> replacements = new();
    private ICoreServerAPI server;

    public override bool ShouldLoad(EnumAppSide side) => side == EnumAppSide.Server;

    public override void StartServerSide(ICoreServerAPI api)
    {
        server = api;
        var paintings = api.World.Blocks.Where(block => block?.Code != null && block.Shape?.Base != null);
        var candidates = paintings.Where(block => block.Code.Domain == "feverstonewilds"
                && block.Code.Path.StartsWith("fsw-painting-", StringComparison.Ordinal))
            .OrderBy(block => block.Code.Path, StringComparer.Ordinal)
            .ToLookup(Mount);

        foreach (var original in paintings.Where(block => block.Code.Domain == "game"
                     && block.Code.Path.StartsWith("painting-", StringComparison.Ordinal)))
        {
            var matches = candidates[Mount(original)].ToArray();
            if (matches.Length > 0) replacements.Add(original.Id, matches);
        }
        api.Event.OnSchematicImport += OnSchematicImport;
    }

    // Include the occupied offsets relative to the controller. Equal canvas dimensions
    // alone would allow an offset frame to overlap the wall or its existing filler blocks.
    private static (AssetLocation, string, float, string) Mount(Block block)
    {
        var offsets = new List<string>();
        block.GetBehavior<BlockBehaviorMultiblock>()?.IterateOverEach(new BlockPos(0), pos =>
        {
            offsets.Add($"{pos.X},{pos.Y},{pos.Z}");
            return true;
        });
        return (block.Shape.Base, block.Variant["side"], block.Shape.rotateY, string.Join(";", offsets));
    }

    private void OnSchematicImport(IBlockAccessor accessor, IWorldAccessor world, BlockPos start,
        Dictionary<uint, Dictionary<string, byte[]>> modData, Rectanglei? chunkBounds)
    {
        foreach (var (index, tags) in modData)
        {
            if (!tags.ContainsKey(Marker)) continue;
            const uint mask = BlockSchematic.PosBitMask;
            var pos = start.AddCopy((int)(index & mask), (int)((index >> 20) & mask), (int)((index >> 10) & mask));
            if (chunkBounds.HasValue && !chunkBounds.Value.Contains(pos.X, pos.Z)) continue;
            if (!replacements.TryGetValue(accessor.GetBlock(pos, BlockLayersAccess.Solid).Id, out var matches)) continue;

            var random = new LCGRandom(world.Seed);
            random.InitPositionSeed(pos.X, pos.InternalY, pos.Z);
            if (random.NextInt(100) < ReplacementChancePercent)
            {
                accessor.ExchangeBlock(matches[random.NextInt(matches.Length)].Id, pos);
            }
        }
    }

    public override void Dispose()
    {
        if (server != null) server.Event.OnSchematicImport -= OnSchematicImport;
        base.Dispose();
    }
}
