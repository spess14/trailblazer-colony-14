using System.Linq;
using System.Numerics;
using Content.Shared._Moffstation.Extensions;
using Content.Shared.Examine;
using Content.Shared.Interaction;
using Content.Shared.Light.Components;
using Content.Shared.Light.EntitySystems;
using Content.Shared.Popups;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;

namespace Content.Shared._tc14.Roofing;

/// <summary>
/// Manages the RRD.
/// </summary>
// ReSharper disable once InconsistentNaming
public sealed partial class RRDSystem : EntitySystem
{
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private SharedMapSystem _map = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private SharedRoofSystem _roof = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private EntityQuery<IsRoofComponent> _roofQuery;

    [SubscribeLocalEvent]
    private void OnActivateInWorld(EntityUid uid, RRDComponent component, ref ActivateInWorldEvent args)
    {
        if (args.Handled)
            return;

        component.IsPlacingRoof = !component.IsPlacingRoof;
        var message = component.IsPlacingRoof ? Loc.GetString("rrd-now-placing") : Loc.GetString("rrd-now-removing");
        _popup.PopupEntity(message, uid, args.User);
        Dirty(uid, component);
    }

    // Shamelessly copied from SoilManagerSystem, and the SoilManagerSystem had this copied from somewhere else.
    // Surely there must be a helper function for this.
    private bool GetInteractedWithTileDef(ref AfterInteractEvent args, out TileRef tileRef)
    {
        tileRef = TileRef.Zero;
        if (!args.CanReach || args.Handled)
            return false;

        var location = args.ClickLocation.AlignWithClosestGridTile();
        var locationMap = _transform.ToMapCoordinates(location);
        if (locationMap.MapId == MapId.Nullspace)
            return false;

        if (!TryComp<MapGridComponent>(location.EntityId, out var mapGrid))
            return false;
        var gridUid = location.EntityId;
        tileRef = _map.GetTileRef(gridUid, mapGrid, location);
        return true;
    }

    private List<TileRef> FloodFill(Entity<MapGridComponent, RoofComponent> map, MapCoordinates clickCoords, bool isPlacingRoof)
    {
        var tilesProcessed = 0;
        var queue = new Queue<TileRef>();
        var tiles = new List<TileRef>();
        Vector2i[] directions = {new Vector2i(1,0), new Vector2i(-1,0), new Vector2i(0, 1), new Vector2i(0, -1)};
        var startingTileRef = _map.GetTileRef(map, clickCoords);
        queue.Enqueue(startingTileRef);
        while (queue.Count > 0)
        {
            tilesProcessed += 1;
            if (tilesProcessed > 441)
                return [];
            var tileRef = queue.Dequeue();
            if (_roof.IsRooved(map, tileRef.GridIndices) && isPlacingRoof)
                continue;
            if (HasForcedRoof(new MapCoordinates(tileRef.GridIndices, clickCoords.MapId)) && !isPlacingRoof)
                continue;
            tiles.Add(tileRef);
            foreach (var direction in directions)
            {
                var newRef = _map.GetTileRef(map,
                    tileRef.GridIndices + direction);
                if (!tiles.Contains(newRef) && !queue.Contains(newRef))
                    queue.Enqueue(newRef);
            }
        }
        return tiles;
    }

    public bool HasForcedRoof(MapCoordinates coords)
    {
        // TODO fix this without using this awkward offset
        var coordsNew = new MapCoordinates(coords.Position + new Vector2(0.5f, 0.5f), coords.MapId);
        var entities = _lookup.GetEntitiesIntersecting(coordsNew);
        return _roofQuery.ResolveAll(entities, logMissing: false).Any();
    }

    //TODO move to an extension of SharedRoofSystem in _tc14 namespace
    public int HasNearbyRoof(Entity<MapGridComponent, RoofComponent> grid, Vector2i index)
    {
        var roofsCount = 0;
        var roofs = GetNearbyRoof(index);
        // not using LINQ since I might potentially make something that fills the room with roof
        foreach (var roof in roofs)
        {
            if (_roof.IsRooved(grid, roof))
                roofsCount += 1;
        }
        return roofsCount;
    }

    private static List<Vector2i> GetNearbyRoof(Vector2i index)
    {
        // ReSharper disable once UseCollectionExpression
        // does not work with sandboxing
        return new List<Vector2i>
            { index + Vector2i.Down, index + Vector2i.Left, index + Vector2i.Up, index + Vector2i.Right };
    }

    [SubscribeLocalEvent]
    private void OnAfterInteract(EntityUid uid, RRDComponent component, ref AfterInteractEvent args)
    {
        if (args.Handled || !args.CanReach)
            return;

        if (!GetInteractedWithTileDef(ref args, out var tileRef))
            return;

        var user = args.User;
        var location = args.ClickLocation;

        if (!location.IsValid(EntityManager))
            return;

        var gridUid = _transform.GetGrid(location);

        if (gridUid is null)
            return;

        if (!TryComp<MapGridComponent>(gridUid, out var mapGrid) || !TryComp<RoofComponent>(gridUid, out var roofComp))
            return;

        var grid = (gridUid.Value, mapGrid, roofComp);

        var tiles = FloodFill(grid, _transform.ToMapCoordinates(args.ClickLocation), component.IsPlacingRoof);
        foreach (var tileRoof in tiles)
        {
            _roof.SetRoof(grid, tileRoof.GridIndices, component.IsPlacingRoof);
        }
        if (tiles.Count != 0)
            _audio.PlayPredicted(component.SuccessSound, uid, args.User);
    }

    [SubscribeLocalEvent]
    private void OnExamine(EntityUid uid, RRDComponent component, ref ExaminedEvent args)
    {
        if (!args.IsInDetailsRange)
            return;

        var msg = Loc.GetString(component.IsPlacingRoof ? "rrd-examine-constructing" : "rrd-examine-deconstructing");
        args.PushMarkup(msg);
    }
}
