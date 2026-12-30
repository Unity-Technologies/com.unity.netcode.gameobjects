#if UNIFIED_NETCODE
using System;
using NUnit.Framework;
using Unity.Collections;
using Unity.Netcode.Unified;
using UnityEngine.TestTools;

namespace Unity.Netcode.GameObjects.EditorTests
{
    internal class UnifiedTransportTests
    {
        private const byte k_PayloadValue = 0xFF;

        /// <summary>
        /// The length prefix of a <see cref="TransportRpc"/> comes from the remote peer.
        /// A length from 1 to <see cref="FixedBytes1280.Capacity"/> round-trips. Any other length leaves the RPC empty and reads nothing past the prefix.
        /// </summary>
        [Test]
        public unsafe void Deserialize_OnlyAcceptsLengthsThatFitTheBuffer([Values(-1, 0, FixedBytes1280.Capacity, FixedBytes1280.Capacity + 1)] int length)
        {
            var isValid = length > 0 && length <= FixedBytes1280.Capacity;

            var payloadSize = Math.Max(length, 0);
            var packet = new NativeArray<byte>(sizeof(int) + payloadSize, Allocator.Temp);
            var writer = new DataStreamWriter(packet);
            writer.WriteInt(length);
            for (var i = 0; i < payloadSize; ++i)
            {
                writer.WriteByte(k_PayloadValue);
            }

            // Same call shape as TransportRpc.InvokeExecute.
            var reader = new DataStreamReader(packet);
            var rpc = new TransportRpc();
            rpc.Deserialize(ref reader, default, ref rpc);

            Assert.IsFalse(reader.HasFailedReads, $"Length {length} attempted a read past the end of the packet.");
            if (isValid)
            {
                Assert.AreEqual(length, rpc.Value.Buffer.Length, "A valid length did not round-trip.");
                Assert.AreEqual(sizeof(int) + length, reader.GetBytesRead(), "A valid payload was not fully read.");
                var buffer = FixedBytes1280.GetUnsafePtr(rpc.Value.Buffer);
                for (var i = 0; i < length; ++i)
                {
                    Assert.AreEqual(k_PayloadValue, buffer[i], $"Payload byte {i} did not round-trip.");
                }
            }
            else
            {
                Assert.AreEqual(0, rpc.Value.Buffer.Length, $"Length {length} was accepted.");
                // An unread payload makes RpcSystem's size check fail, which disconnects the sender with InvalidRpc.
                Assert.AreEqual(sizeof(int), reader.GetBytesRead(), $"Length {length} read past its length prefix.");
            }
        }

        /// <summary>
        /// A valid length whose payload is one byte short leaves the RPC empty, rather than delivering a cleared buffer.
        /// </summary>
        [Test]
        public void Deserialize_LeavesRpcEmptyWhenPayloadIsShort()
        {
            const int length = FixedBytes1280.Capacity;
            var packet = new NativeArray<byte>(sizeof(int) + length - 1, Allocator.Temp);
            var writer = new DataStreamWriter(packet);
            writer.WriteInt(length);

            var reader = new DataStreamReader(packet);
            var rpc = new TransportRpc();
            // With collections checks on, DataStreamReader logs an error for the short read, which is expected here.
            LogAssert.ignoreFailingMessages = true;
            try
            {
                rpc.Deserialize(ref reader, default, ref rpc);
            }
            finally
            {
                LogAssert.ignoreFailingMessages = false;
            }

            Assert.IsTrue(reader.HasFailedReads, "The short payload did not fail to read.");
            Assert.AreEqual(0, rpc.Value.Buffer.Length, "A short payload was accepted.");
        }
    }
}
#endif
