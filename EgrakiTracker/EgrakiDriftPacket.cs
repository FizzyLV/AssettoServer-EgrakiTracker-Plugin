using AssettoServer.Network.ClientMessages;
using AssettoServer.Shared.Model;

namespace EgrakiTracker.Packets;

[OnlineEvent(Key = "EGR_DriftScore")]
public class EgrakiDriftPacket : OnlineEvent<EgrakiDriftPacket>
{
    [OnlineEventField(Name = "score")]
    public int Score = 0;

    [OnlineEventField(Name = "combo")]
    public float Combo = 1f;

    [OnlineEventField(Name = "speed")]
    public float Speed = 0f;

    [OnlineEventField(Name = "angle")]
    public float Angle = 0f;

    [OnlineEventField(Name = "angleMulti")]
    public float AngleMultiplier = 0f;

    [OnlineEventField(Name = "speedMulti")]
    public float SpeedMultiplier = 0f;

    [OnlineEventField(Name = "tandemMulti")]
    public float TandemMultiplier = 0f;
}