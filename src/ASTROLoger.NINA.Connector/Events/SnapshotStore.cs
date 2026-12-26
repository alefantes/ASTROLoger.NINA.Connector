using System.ComponentModel.Composition;
using System.Threading;

namespace ASTROLoger.NINA.Connector.Events;

[Export(typeof(SnapshotStore))]
[PartCreationPolicy(CreationPolicy.Shared)]
public sealed class SnapshotStore
{
    private SessionStatusPayload? latestSession;
    private SavedImagePayload? latestImage;
    private EquipmentSnapshotPayload? latestEquipment;

    public SessionStatusPayload? CurrentSession => Volatile.Read(ref latestSession);
    public SavedImagePayload? CurrentImage => Volatile.Read(ref latestImage);
    public EquipmentSnapshotPayload? CurrentEquipment => Volatile.Read(ref latestEquipment);

    public void UpdateSession(SessionStatusPayload payload) => Volatile.Write(ref latestSession, payload);
    public void UpdateImage(SavedImagePayload payload) => Volatile.Write(ref latestImage, payload);
    public void UpdateEquipment(EquipmentSnapshotPayload payload) => Volatile.Write(ref latestEquipment, payload);

    public void ClearLiveSnapshots()
    {
        Volatile.Write(ref latestSession, null);
        Volatile.Write(ref latestEquipment, null);
    }
}
