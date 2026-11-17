using System.ComponentModel.Composition;
using System.Threading;

namespace ASTROLoger.NINA.Connector.Events;

[Export(typeof(SnapshotStore))]
[PartCreationPolicy(CreationPolicy.Shared)]
public sealed class SnapshotStore
{
    private SessionStatusPayload? latestSession;
    private SavedImagePayload? latestImage;
    private FilterWheelPayload? latestFilterWheel;

    public SessionStatusPayload? CurrentSession => Volatile.Read(ref latestSession);
    public SavedImagePayload? CurrentImage => Volatile.Read(ref latestImage);
    public FilterWheelPayload? CurrentFilterWheel => Volatile.Read(ref latestFilterWheel);

    public void UpdateSession(SessionStatusPayload payload) => Volatile.Write(ref latestSession, payload);
    public void UpdateImage(SavedImagePayload payload) => Volatile.Write(ref latestImage, payload);
    public void UpdateFilterWheel(FilterWheelPayload payload) => Volatile.Write(ref latestFilterWheel, payload);
}
