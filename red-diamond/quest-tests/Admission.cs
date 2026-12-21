// Compile the actual admission handler against a tiny relay stub. The stub
// deliberately leaves kicked players connected until an explicit disconnect.
using System.Text.Json;
using ReadyM.Api.Idents;
using ReadyM.SDK.Archetypes.Core;
using ReadyM.SDK.Server.Events;
using ReadyM.Relay.Server.Sdk.Players;
using Microsoft.Extensions.Logging;

namespace ReadyM.Api.Idents { public readonly record struct PlayerId(int Value); }
namespace ReadyM.SDK.Archetypes.Core { public readonly record struct Player(PlayerId PlayerId); }
namespace ReadyM.SDK.Attributes { public class ServiceAttribute : Attribute { } }
namespace LiteNetLib { public enum DisconnectReason { Left } }
namespace Microsoft.Extensions.Logging
{
    public class ILogger
    {
        public void LogWarning(string message) { }
        public void LogInformation(string message, int cap) { }
    }
}
namespace ReadyM.Relay.Server.Sdk.Players
{
    public class IPlayers
    {
        internal readonly List<PlayerId> Removed = [];
        public void Kick(PlayerId id) => Removed.Add(id);
    }
}
namespace ReadyM.SDK.Server.Events
{
    public class IServerEvents
    {
        public event Action<Player, Guid>? OnPlayerConnected;
        public event Action<Player, Guid, LiteNetLib.DisconnectReason>? OnPlayerDisconnected;
        public void Connect(int id, Guid account) => OnPlayerConnected?.Invoke(new Player(new(id)), account);
        public void Disconnect(int id, Guid account) =>
            OnPlayerDisconnected?.Invoke(new Player(new(id)), account, LiteNetLib.DisconnectReason.Left);
    }
}

namespace CoopQuestSync.Server
{
    public class QuestSyncConfig { public bool NativeCampaign { get; init; } }
    public sealed partial class StoryAdmission
    {
        public static void RunTests(Action<bool, string> check)
        {
            string before = Directory.GetCurrentDirectory();
            var tmp = Directory.CreateTempSubdirectory("red-diamond-admission-");
            try
            {
                Guid campaign = Guid.NewGuid(), generation = Guid.NewGuid();
                Guid host = Guid.NewGuid(), guest = Guid.NewGuid(), late = Guid.NewGuid(), outsider = Guid.NewGuid();
                Directory.SetCurrentDirectory(tmp.CreateSubdirectory(campaign.ToString("N")).FullName);
                void Access(Guid boot, int slots = 2) =>
                    File.WriteAllText("room-access.json", JsonSerializer.Serialize(new {
                        Room = campaign, Boot = boot, Capacity = slots, Members = new[] { host, guest, late }
                    }));
                var relay = new IServerEvents();
                var clients = new IPlayers();
                var gate = new StoryAdmission(new QuestSyncConfig { NativeCampaign = true }, relay, clients, new ILogger());
                Access(generation);
                gate.Start();
                relay.Connect(1, host);
                check(clients.Removed.Count == 1 && gate.present.Count == 0, "No subscriber before startup");
                var accepted = new List<Guid>();
                var left = new List<Guid>();
                gate.Admitted += (_, account) => accepted.Add(account);
                gate.Departed += (_, account, _) => left.Add(account);
                relay.Connect(2, outsider);
                relay.Connect(3, Guid.Empty);
                relay.Disconnect(2, outsider);
                check(accepted.Count == 0 && left.Count == 0 && clients.Removed.Count == 3, "Rejected visitor created a quest session");
                Access(Guid.NewGuid());
                relay.Connect(4, host);
                Access(generation, 3);
                relay.Connect(5, host);
                File.WriteAllText("room-access.json", "{");
                relay.Connect(6, host);
                check(accepted.Count == 0 && clients.Removed.Count == 6, "Changed or unreadable room membership");
                Access(generation);
                relay.Connect(7, host);
                relay.Connect(7, host);
                relay.Connect(8, host);
                relay.Connect(9, guest);
                relay.Connect(10, late);
                check(accepted.SequenceEqual([host, guest]) && clients.Removed.Count == 8, "Duplicate or full-room session");
                relay.Disconnect(8, host);
                relay.Disconnect(9, late);
                check(left.Count == 0 && gate.present.Count == 2, "Rejected or stale departure removed another player");
                relay.Disconnect(9, guest);
                relay.Connect(9, late);
                relay.Disconnect(9, guest);
                check(left.SequenceEqual([guest]) && accepted.SequenceEqual([host, guest, late]) &&
                    gate.present[new PlayerId(9)] == late, "Reused connection id");
                gate.Stop();
                relay.Connect(11, guest);
                relay.Disconnect(7, host);
                check(accepted.Count == 3 && left.Count == 1 && gate.present.Count == 0, "Unsubscribe on stop");
                var standard = new StoryAdmission(new QuestSyncConfig(), relay, clients, new ILogger());
                standard.Admitted += (_, account) => accepted.Add(account);
                standard.Start();
                relay.Connect(12, outsider);
                check(accepted.Count == 3 && clients.Removed.Count == 8, "Non-story server intercepted");
                standard.Stop();
            }
            finally
            {
                Directory.SetCurrentDirectory(before);
                tmp.Delete(recursive: true);
            }
        }
    }
}
