using Core.Localization;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Shapez2Multiplayer.Packets
{
    public class PlayerInfoPacket : IPacket
    {
        public static string LocalBuild => "SP2-1/" + GameEnvironmentManager.Version + "/" + (int)Savegame.CurrentVersion;
        public string Build { get; set; } = LocalBuild;
        public string Name { get; set; }
        public PlayerInfoPacket() { }
        public PlayerInfoPacket(string name) {
            Name = name;
        }
        public void Decode(Stream stream)
        {
            using BinaryReader reader = new BinaryReader(stream);
            Name = reader.ReadString();
            Build = reader.ReadString();
        }

        public bool Encode(Stream stream)
        {
            using BinaryWriter writer = new BinaryWriter(stream);
            writer.Write(Name);
            writer.Write(Build);
            return true;
        }

        // The host validates this before loading any game data.
        public void Handle(IConnection? connection, InfoConnection? routedFrom = null) { }
    }
}
