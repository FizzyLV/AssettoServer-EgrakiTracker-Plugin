using AssettoServer.Network.ClientMessages;
using AssettoServer.Shared.Model;

namespace EgrakiTracker.Packets;

[OnlineEvent(Key = "EGR_DriftEnd")]
public class EgrakiDriftEndPacket : OnlineEvent<EgrakiDriftEndPacket>
{
    [OnlineEventField(Name = "score")]
    public int Score = 0;

    [OnlineEventField(Name = "reason", Size = 32)]
    public string Reason = "";
}