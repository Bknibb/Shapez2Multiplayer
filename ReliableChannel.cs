using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using K4os.Compression.LZ4;
using Shapez2Multiplayer.Packets;

namespace Shapez2Multiplayer
{
    // A channel belongs to exactly one connection. Both transports use one
    // reliable, ordered lane. Never let a later edit pass a partially sent edit.
    public sealed class ReliableChannel
    {
        const uint Protocol = 0x01325053; // SP2, wire revision 1
        const int Header = 16;
        public const int BlockSize = 64 * 1024;
        public const int MaxSize = 100 * 1024 * 1024;
        const int MaxQueue = MaxSize + 16 * 1024 * 1024;
        readonly Queue<byte[]> pending = new Queue<byte[]>();
        readonly Func<byte[], bool> transmit;
        readonly Func<long> clock;
        long? blockedSince;
        int bytes, offset, received;
        uint sending, expecting;
        byte[]? incoming;
        public bool Failed { get; private set; }
        public bool Busy => pending.Count > 0;
        public int Received => received;
        public int Total => incoming?.Length ?? 0;

        public ReliableChannel(Func<byte[], bool> transmit, Func<long>? clock = null)
        {
            this.transmit = transmit;
            this.clock = clock ?? (() => (long)(System.Diagnostics.Stopwatch.GetTimestamp() *
                (1000.0 / System.Diagnostics.Stopwatch.Frequency)));
        }

        public bool Send(byte[] data, Packet kind)
        {
            if (Failed) return false;
            // Drop stale, replaceable previews during backpressure so dragging
            // large blueprints cannot overflow the queue or stall real edits.
            bool droppable = kind == Packet.Cursor || kind == Packet.PlacementIndicatorData ||
                             kind == Packet.UpdateBuildingMassSelection || kind == Packet.UpdateIslandMassSelection;
            if (Busy && droppable) return true;
            if (data.Length < 2 || data.Length > MaxSize)
            {
                if (droppable) return false;
                Failed = true;
                return false;
            }
            if (pending.Count >= 2048)
            {
                Failed = true;
                return false;
            }
            var compressed = LZ4Pickler.Pickle(data);
            if (compressed.Length > MaxQueue - bytes)
            {
                if (droppable) return false;
                Failed = true;
                return false;
            }
            pending.Enqueue(compressed);
            bytes += compressed.Length;
            if (pending.Count == 1) Pump(1);
            return !Failed;
        }

        public void Pump(int budget = 4)
        {
            while (!Failed && Busy && budget-- > 0)
            {
                var data = pending.Peek();
                int count = Math.Min(BlockSize, data.Length - offset);
                var frame = new byte[Header + count];
                BinaryPrimitives.WriteUInt32LittleEndian(frame, Protocol);
                BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(4), sending);
                BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(8), data.Length);
                BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(12), offset);
                Buffer.BlockCopy(data, offset, frame, Header, count);
                if (!transmit(frame))
                {
                    long now = clock();
                    blockedSince ??= now;
                    if (now - blockedSince.Value >= 15000) Failed = true;
                    return;
                }
                blockedSince = null;
                offset += count;
                if (offset != data.Length) continue;
                sending++;
                offset = 0;
                bytes -= pending.Dequeue().Length;
            }
        }

        public byte[]? Receive(byte[] frame)
        {
            if (frame.Length <= Header || frame.Length > Header + BlockSize ||
                BinaryPrimitives.ReadUInt32LittleEndian(frame) != Protocol)
                throw new InvalidDataException("Incompatible multiplayer frame. Check mod versions.");
            uint sequence = BinaryPrimitives.ReadUInt32LittleEndian(frame.AsSpan(4));
            int total = BinaryPrimitives.ReadInt32LittleEndian(frame.AsSpan(8));
            int position = BinaryPrimitives.ReadInt32LittleEndian(frame.AsSpan(12));
            if (sequence != expecting || position != received || total <= received ||
                total > MaxSize + 8 || (incoming != null && incoming.Length != total) ||
                frame.Length - Header != Math.Min(BlockSize, total - received))
                throw new InvalidDataException("Unexpected multiplayer sequence, offset or size.");
            incoming ??= new byte[total];
            Buffer.BlockCopy(frame, Header, incoming, received, frame.Length - Header);
            received += frame.Length - Header;
            if (received != total) return null;
            var complete = incoming;
            incoming = null;
            received = 0;
            expecting++;
            int size = LZ4Pickler.UnpickledSize(complete);
            if (size < 2 || size > MaxSize) throw new InvalidDataException("Invalid decoded size.");
            return LZ4Pickler.Unpickle(complete);
        }
    }
}
