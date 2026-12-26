using NINA.Core.Model;
using NINA.Core.Utility;
using NINA.Image.ImageData;
using NINA.WPF.Base.Interfaces.Mediator;
using System.ComponentModel.Composition;
using System.IO;

namespace ASTROLoger.NINA.Connector.Events;

[Export(typeof(ImageEventCollector))]
[PartCreationPolicy(CreationPolicy.Shared)]
public sealed class ImageEventCollector : IDisposable
{
    private readonly IImageSaveMediator images;
    private readonly SnapshotStore store;
    private bool initialized;

    [ImportingConstructor]
    public ImageEventCollector(IImageSaveMediator images, SnapshotStore store)
    {
        this.images = images;
        this.store = store;
    }

    public void Initialize()
    {
        if (initialized) return;
        images.ImageSaved += OnImageSaved;
        initialized = true;
    }

    private void OnImageSaved(object? sender, ImageSavedEventArgs args)
    {
        try
        {
            var metadata = args.MetaData;
            var exposureStarted = metadata?.Image?.ExposureStart;
            var payload = new SavedImagePayload(
                SafeFileName(args.PathToImage),
                EmptyToNull(metadata?.Target?.Name),
                EmptyToNull(metadata?.Camera?.Name),
                EmptyToNull(metadata?.Image?.ImageType),
                EmptyToNull(args.Filter ?? metadata?.FilterWheel?.Filter),
                FiniteOrNull(metadata?.Image?.ExposureTime),
                exposureStarted is { } start && start != DateTime.MinValue ? new DateTimeOffset(start.ToUniversalTime()) : null,
                metadata?.Image?.ExposureNumber >= 0 ? metadata.Image.ExposureNumber : null);

            store.UpdateImage(payload);
        }
        catch (Exception ex)
        {
            Logger.Error("ASTROLoger Connector could not read saved image metadata", ex);
        }
    }

    private static string? SafeFileName(Uri? path) =>
        path is null ? null : Path.GetFileName(Uri.UnescapeDataString(path.IsFile ? path.LocalPath : path.AbsolutePath));

    private static string? EmptyToNull(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;

    private static double? FiniteOrNull(double? value) => value.HasValue && double.IsFinite(value.Value) ? value : null;

    public void Dispose()
    {
        if (!initialized) return;
        images.ImageSaved -= OnImageSaved;
        initialized = false;
    }
}
