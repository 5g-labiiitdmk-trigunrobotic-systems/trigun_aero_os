using TrigunAeroOS.Application.Abstractions.Gis;
using TrigunAeroOS.Application.Abstractions.Persistence;
using TrigunAeroOS.Application.Missions;
using TrigunAeroOS.Application.Security;
using TrigunAeroOS.Domain.Audit;
using TrigunAeroOS.Domain.Maps;
using TrigunAeroOS.Domain.Security;

namespace TrigunAeroOS.Application.Maps;

/// <summary>Result of an import: the new layer, or why the file was refused.</summary>
public sealed record MapImportResult(MapLayer? Layer, GisInspection Inspection)
{
    public bool Succeeded => Layer is not null;
}

/// <summary>
/// Map layer import (GIS-002 to GIS-007). A file is inspected first; only an accepted file is
/// copied into managed storage and recorded. Refusals are audited too, so a reviewer can see
/// what was tried.
/// </summary>
public sealed class MapLayerService(
    IUnitOfWorkFactory unitOfWorkFactory,
    AuthorizationService authorization,
    IGisFileInspector inspector,
    IMapFileStore store,
    TimeProvider timeProvider)
{
    public async Task<IReadOnlyList<MapLayer>> ListAsync(PageRequest page, CancellationToken cancellationToken)
    {
        await authorization.RequireAsync(Permission.ViewMapLayers, cancellationToken).ConfigureAwait(false);
        await using var uow = await unitOfWorkFactory.BeginAsync(cancellationToken).ConfigureAwait(false);
        return await uow.MapLayers.ListAsync(page, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Checks a file without importing it, so the user can see problems first.</summary>
    public async Task<GisInspection> InspectAsync(string filePath, CancellationToken cancellationToken)
    {
        await authorization.RequireAsync(Permission.ManageMapLayers, cancellationToken).ConfigureAwait(false);
        return await inspector.InspectAsync(filePath, cancellationToken).ConfigureAwait(false);
    }

    public async Task<MapImportResult> ImportAsync(string filePath, string layerName, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        var actor = await authorization.RequireAsync(Permission.ManageMapLayers, cancellationToken).ConfigureAwait(false);
        var inspection = await inspector.InspectAsync(filePath, cancellationToken).ConfigureAwait(false);
        var now = timeProvider.GetUtcNow();
        var originalName = Path.GetFileName(filePath);

        if (!inspection.CanImport)
        {
            await using var refused = await unitOfWorkFactory.BeginAsync(cancellationToken).ConfigureAwait(false);
            await refused.AuditEvents.AppendAsync(
                AuditEvent.Create(Guid.NewGuid(), actor.UserId, MissionEventTypes.MapLayerRejected, "map_layer", null, now,
                    AuditDetails.Of(("file", Truncate(originalName)), ("errors", inspection.Errors.Count))),
                cancellationToken).ConfigureAwait(false);
            await refused.CommitAsync(cancellationToken).ConfigureAwait(false);
            return new MapImportResult(null, inspection);
        }

        var id = Guid.NewGuid();
        var storedName = await store.StoreAsync(filePath, id, ".geojson", inspection.Sha256!, cancellationToken).ConfigureAwait(false);
        var layer = MapLayer.Create(
            id,
            layerName,
            inspection.Format!.Value,
            inspection.Crs ?? "EPSG:4326",
            storedName,
            Truncate(originalName),
            inspection.SizeBytes,
            inspection.Sha256!,
            inspection.FeatureCount,
            inspection.Bounds,
            string.Join(',', inspection.GeometryTypes),
            actor.UserId,
            now);

        await using var uow = await unitOfWorkFactory.BeginAsync(cancellationToken).ConfigureAwait(false);
        await uow.MapLayers.AddAsync(layer, cancellationToken).ConfigureAwait(false);
        await uow.AuditEvents.AppendAsync(
            AuditEvent.Create(Guid.NewGuid(), actor.UserId, MissionEventTypes.MapLayerImported, "map_layer", layer.Id.ToString(), now,
                AuditDetails.Of(("file", layer.OriginalFileName), ("sha256", layer.Sha256), ("features", layer.FeatureCount))),
            cancellationToken).ConfigureAwait(false);
        await uow.CommitAsync(cancellationToken).ConfigureAwait(false);
        return new MapImportResult(layer, inspection);
    }

    private static string Truncate(string name) => name.Length <= MapLayer.MaxFileNameLength ? name : name[..MapLayer.MaxFileNameLength];
}
