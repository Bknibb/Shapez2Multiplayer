using System.Diagnostics;
using System.Runtime.Loader;
using Shapez2Multiplayer;
using Shapez2Multiplayer.Packets;
using Game.Core.Research;
using Game.Core.Blueprint;
using ENet;
using Packet = Shapez2Multiplayer.Packets.Packet;

class Program
{
    static byte[] RandomBytes(int size)
    {
        byte[] data = new byte[size];
        new Random(size).NextBytes(data);
        return data;
    }
    static void Check(bool ok, string name)
    {
        if (!ok) throw new Exception("FAIL " + name);
        Console.WriteLine("PASS " + name);
    }
    static void Main()
    {
        AssemblyLoadContext.Default.Resolving += (ctx, name) =>
        {
            string path = Path.Combine(Environment.GetEnvironmentVariable("SPZ2_PATH")!, name.Name + ".dll");
            return File.Exists(path) ? ctx.LoadFromAssemblyPath(path) : null;
        };
        Research();
        Transfers();
        Broadcast();
        Loopback();
    }
    static void Research()
    {
        var snapshot = new ResearchManager.SerializedData {
            Shapes = new ResearchShapeStorage.SerializedData(),
            ResearchProgress = new ResearchUnlockProgressManager.SerializedData(),
            BlueprintCurrency = new BlueprintCurrencyManager.SerializedData { BlueprintCurrency = new BlueprintCurrency(847364L, 3) },
            PointCurrency = new ResearchPointStorage.SerializedData { Points = 51, TotalSpent = 72 },
            LinearUpgrades = new ResearchLinearUpgradeManager.SerializedData(),
            PlayerLevel = new ResearchPlayerLevelManager.SerializedData { Level = 9 },
            PlayerLevelGoals = new ResearchPlayerLevelGoalManager.SerializedData()
        };
        snapshot.ResearchProgress.UnlockedUpgradeIds.Add("belt");
        snapshot.Shapes.StoredShapes.Add("test", 4294967399L);
        snapshot.Shapes.StoredShapes.Add("second", 3);
        snapshot.LinearUpgrades.UpgradeLevels.Add("speed", 7);
        snapshot.PlayerLevelGoals.GoalLevels.Add("job", 13);
        var bytes = PacketExtensions.Encode(new SyncResearchManagerPacket(snapshot))!;
        var result = ((SyncResearchManagerPacket)PacketExtensions.Decode(bytes)).ResearchManagerSerializedData;
        Check(result.Shapes.StoredShapes["test"] == 4294967399L && result.Shapes.StoredShapes["second"] == 3 &&
            result.PlayerLevel.Level == 9 && result.PlayerLevelGoals.GoalLevels["job"] == 13 &&
            result.PointCurrency.Points == 51 && result.LinearUpgrades.UpgradeLevels["speed"] == 7 &&
            result.BlueprintCurrency.BlueprintCurrency.Equals(snapshot.BlueprintCurrency.BlueprintCurrency), "64-bit shape counts, currency, operator level and jobs");
        var goal = new LevelUpPlayerLevelGoalPacket(new PlayerLevelGoalId("line"), 8);
        var copy = (LevelUpPlayerLevelGoalPacket)PacketExtensions.Decode(PacketExtensions.Encode(goal)!);
        Check(copy.ExpectedLevel == 8 && copy.PlayerLevelGoalId.Id == "line", "goal request includes previous level");
        var wrapped = new SendToAllPacket(new ViewportPropertyChangedPacket(5, 6, true, false));
        var decoded = (SendToAllPacket)PacketExtensions.Decode(PacketExtensions.Encode(wrapped)!);
        var routed = PacketExtensions.Decode(PacketExtensions.Encode(decoded.Packet, 42)!, out var sender);
        Check(sender == 42 && ((ViewportPropertyChangedPacket)routed).BuildingLayer == 6, "sender and viewport round trip");
        try {
            PacketExtensions.Decode(PacketExtensions.Encode(new SendToAllPacket(new FinishedConnectingPacket()))!);
            throw new Exception("bad relay accepted");
        } catch (InvalidDataException) { Check(true, "reject relayed control packet"); }
    }
    static void Transfers()
    {
        var frames = new List<byte[]>();
        int tries = 0;
        var sender = new ReliableChannel(frame => { if (++tries % 3 == 1) return false; frames.Add(frame); return true; });
        var payloads = new[]{RandomBytes(4000003), RandomBytes(321), RandomBytes(1048576), new byte[81920]};
        foreach (var data in payloads) sender.Send(data, Packet.PlayerAction);
        for (int i = 0; i < 500 && sender.Busy; i++) sender.Pump();
        var receiver = new ReliableChannel(_ => true);
        var results = frames.Select(receiver.Receive).Where(b => b != null).ToArray();
        Check(!sender.Busy && results.Length == payloads.Length &&
            payloads.Select((p,i) => p.SequenceEqual(results[i]!)).All(ok => ok), "ordered edits behind large transfers with repeated send failures");
        foreach (var invalid in new[] { frames[1], frames[0][..50], new byte[23] })
        {
            try { new ReliableChannel(_ => true).Receive(invalid); throw new Exception("bad frame accepted"); }
            catch (InvalidDataException) { }
        }
        Check(true, "reject reordered, truncated and incompatible frames");
        long ms = 0;
        var blocked = new ReliableChannel(_ => false, () => ms);
        blocked.Send(payloads[1], Packet.PlayerAction);
        ms += 16000;
        blocked.Pump();
        Check(blocked.Failed, "blocked peer times out");
        var previewFrames = new List<byte[]>();
        var previewSender = new ReliableChannel(frame => { previewFrames.Add(frame); return true; });
        previewSender.Send(RandomBytes(512 * 1024), Packet.Savegame);
        for (int i = 0; i < 3000; i++)
            if (!previewSender.Send(RandomBytes(4096), Packet.PlacementIndicatorData)) throw new Exception("preview drop returned false");
        Check(!previewSender.Failed, "placement preview spam during backpressure does not fail channel");
        while (previewSender.Busy) previewSender.Pump();
        Check(!previewSender.Send(new byte[ReliableChannel.MaxSize + 10], Packet.PlacementIndicatorData) && !previewSender.Failed,
            "oversized placement preview is rejected without failing channel");
        var flushFrames = new List<byte[]>();
        var flusher = new ReliableChannel(frame => { flushFrames.Add(frame); return true; });
        flusher.Send(RandomBytes(256 * 1024), Packet.Savegame);
        flusher.Send(PacketExtensions.Encode(new DisconnectReasonPacket(MultiplayerCore.DisconnectReason.Kicked))!, Packet.DisconnectReason);
        flusher.Pump(64);
        Check(!flusher.Busy && flushFrames.Count >= 2, "disconnect reason flushes behind queued data");
    }
    sealed class TestPeer(uint id) : IConnection
    {
        public uint Id => id;
        public uint UniversalId => id;
        public int Ping => 0;
        public int Attempts;
        public ReliableChannel Channel { get; } = new ReliableChannel(_ => true);
        public bool Equals(IConnection? other) => ReferenceEquals(this, other);
        public bool Send(byte[] data, Packet kind) { Attempts++; return id != 1; }
        public void Close() {}
    }
    sealed class TestSocket : ISocketManager
    {
        public IReadOnlyCollection<IConnection> Connected => Array.Empty<IConnection>();
        public bool Valid => true;
        public event Action<IConnection> ConnectedEvent {add {} remove {}}
        public event Action<IConnection> DisconnectedEvent {add {} remove {}}
        public event Action<IConnection,byte[]> MessageEvent {add {} remove {}}
        public void Close() {}
        public void Update() {}
    }
    static void Broadcast()
    {
        var server = new ShapezSocketManager(new TestSocket());
        var clients = (Dictionary<uint,IConnection>)typeof(ShapezSocketManager)
            .GetField("admitted", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .GetValue(server)!;
        var first = new TestPeer(1);
        var second = new TestPeer(2);
        clients.Add(1,first);
        clients.Add(2,second);
        Check(!server.SendToAll(new UniversalIDPacket(13)) && first.Attempts == 1 && second.Attempts == 1,
            "a failed broadcast to one player still reaches the next player");
        server.Connecting.Add(second);
        var routed = new byte[] { 1, 1, 0, 0, 0, (byte)Packet.Cursor, 0, 0 };
        server.RelayRouted(routed, Packet.Cursor, first);
        Check(second.Attempts == 1, "relayed packets are buffered while a peer is connecting");
    }
    static void Loopback()
    {
        Check(Library.Initialize(), "ENet native library loads");
        using var host = new Host();
        var address = new Address { Port = (ushort)Random.Shared.Next(41000, 55000) };
        address.SetIP("127.0.0.1");
        host.Create(address, 2);
        using var a = new Host();
        using var b = new Host();
        a.Create(); b.Create();
        a.Connect(address); b.Connect(address);
        var peers = new List<ENetConnection>();
        var clients = new[] { a, b };
        var incoming = clients.Select(_ => new ReliableChannel(_ => false)).ToArray();
        int[] counts = new int[2];
        var messages = new[] { RandomBytes(1200123), RandomBytes(53), RandomBytes(330002) };
        var watch = Stopwatch.StartNew();
        while (watch.Elapsed.TotalSeconds < 15 && counts.Sum() < 6)
        {
            if (host.Service(0, out var ev) > 0 && ev.Type == EventType.Connect)
            {
                var peer = new ENetConnection(ev.Peer);
                peers.Add(peer);
                foreach (var data in messages) peer.Send(data, Packet.PlayerAction);
            }
            foreach (var peer in peers) peer.Channel.Pump();
            for (int i = 0; i < clients.Length; i++)
            {
                while (clients[i].Service(0, out var e) > 0)
                {
                    if (e.Type != EventType.Receive) continue;
                    var bytes = new byte[e.Packet.Length];
                    e.Packet.CopyTo(bytes);
                    e.Packet.Dispose();
                    var data = incoming[i].Receive(bytes);
                    if (data != null && !data.SequenceEqual(messages[counts[i]++])) throw new Exception("mismatch");
                }
            }
            Thread.Sleep(1);
        }
        Check(peers.Count == 2 && counts.All(n => n == 3), "one host and two ENet loopback clients, byte-exact large/small/large in order");
    }
}
