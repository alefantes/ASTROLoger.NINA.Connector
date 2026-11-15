using System.ComponentModel.Composition;
using System.Threading;

namespace ASTROLoger.NINA.Connector.Events;

[Export(typeof(SnapshotStore))]
[PartCreationPolicy(CreationPolicy.Shared)]
public sealed class SnapshotStore
{
    private SessionStatusPayload? latestSession;
    private SavedImagePayload? latestImage;

    public SessionStatusPayload? CurrentSession => Volatile.Read(ref latestSession);
    public SavedImagePayload? CurrentImage => Volatile.Read(ref latestImage);

    public void UpdateSession(SessionStatusPayload payload) => Volatile.Write(ref latestSession, payload);
    public void UpdateImage(SavedImagePayload payload) => Volatile.Write(ref latestImage, payload);
}
