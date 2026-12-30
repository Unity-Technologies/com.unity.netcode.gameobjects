using System;
using System.Collections.Generic;
using NUnit.Framework;
using Unity.Collections;

namespace Unity.Netcode.GameObjects.EditorTests.NetworkVar
{
    /// <summary>
    /// Malformed NetworkVariable collection deltas must be rejected before the collection is resized or allocated.
    /// </summary>
    internal class NetworkVariableDeltaSerializationTests
    {
        // Delta layout: full flag (0 = delta), packed length, change bits, then one element per change bit.
        private static FastBufferReader CorruptDelta(int length, int firstSetBit, int lastSetBit)
        {
            using var writer = new FastBufferWriter(1024, Allocator.Temp);
            writer.WriteByteSafe(0);
            BytePacker.WriteValuePacked(writer, length);
            var changes = new ResizableBitVector(Allocator.Temp);
            using var changesToDispose = changes;
            for (var i = firstSetBit; i <= lastSetBit; ++i)
            {
                changes.Set(i);
            }
            writer.WriteNetworkSerializable(changes);
            for (var i = firstSetBit; i <= lastSetBit; ++i)
            {
                writer.WriteValueSafe(1);
            }
            return new FastBufferReader(writer, Allocator.Temp);
        }

        /// <summary>
        /// UUM-167873: a delta with a negative length, or one that grows without change bits for the new elements,
        /// must be rejected before the collection is resized or allocated.
        /// </summary>
        [Test]
        public void ReadingCorruptDeltaLengthsThrows([Values(-1, 4, int.MaxValue)] int corruptLength)
        {
            // Every collection starts with 2 elements and only bit 3 is set: for length 4 the grown index 2
            // has no change bit, so only the per-index check in ValidateDeltaLength rejects it.
            using (var reader = CorruptDelta(corruptLength, firstSetBit: 3, lastSetBit: 3))
            {
                var list = new List<int> { 1, 2 };
                Assert.Throws<OverflowException>(() => CollectionSerializationUtility.ReadListDelta(reader, ref list), "List<int> delta length");
            }

            using (var reader = CorruptDelta(corruptLength, firstSetBit: 3, lastSetBit: 3))
            {
                var array = new NativeArray<int>(new[] { 1, 2 }, Allocator.Temp);
                try
                {
                    Assert.Throws<OverflowException>(() => CollectionSerializationUtility.ReadNativeArrayDelta(reader, ref array), "NativeArray<int> delta length");
                }
                finally
                {
                    array.Dispose();
                }
            }

#if UNITY_NETCODE_NATIVE_COLLECTION_SUPPORT
            using (var reader = CorruptDelta(corruptLength, firstSetBit: 3, lastSetBit: 3))
            {
                var nativeList = new NativeList<int>(2, Allocator.Temp);
                try
                {
                    nativeList.Add(1);
                    nativeList.Add(2);
                    Assert.Throws<OverflowException>(() => CollectionSerializationUtility.ReadNativeListDelta(reader, ref nativeList), "NativeList<int> delta length");
                }
                finally
                {
                    nativeList.Dispose();
                }
            }
#endif

            using (var reader = CorruptDelta(corruptLength, firstSetBit: 3, lastSetBit: 3))
            {
                var fixedString = new FixedString32Bytes();
                Assert.Throws<OverflowException>(() => new FixedStringSerializer<FixedString32Bytes>().ReadDelta(reader, ref fixedString), "FixedString32Bytes delta length");
            }

            // The change bits' own byte count is longer than the buffer.
            using (var writer = new FastBufferWriter(8, Allocator.Temp))
            {
                writer.WriteValueSafe(corruptLength);
                writer.WriteByteSafe(0xFF);
                using var reader = new FastBufferReader(writer, Allocator.Temp);
                var bits = new ResizableBitVector(Allocator.Temp);
                using var bitsToDispose = bits;
                Assert.Throws<OverflowException>(() => reader.ReadNetworkSerializableInPlace(ref bits), "ResizableBitVector byte count");
            }
        }

        /// <summary>
        /// UUM-167873: a FixedString delta that grows past the FixedString's fixed capacity must be rejected.
        /// Every grown element has a change bit, so this gets past the delta length check.
        /// </summary>
        [Test]
        public void ReadingFixedStringDeltaPastCapacityThrows()
        {
            using var reader = CorruptDelta(100, firstSetBit: 0, lastSetBit: 99);
            var fixedString = new FixedString32Bytes();
            var exception = Assert.Throws<OverflowException>(() => new FixedStringSerializer<FixedString32Bytes>().ReadDelta(reader, ref fixedString));
            // The delta length check throws the same exception type, so check this came from the capacity check.
            StringAssert.Contains("capacity", exception.Message);
        }

        /// <summary>
        /// NativeText can grow, so a delta longer than its capacity grows it instead of throwing.
        /// </summary>
        [Test]
        public void ReadingNativeTextDeltaGrowsCapacity()
        {
            using var reader = CorruptDelta(100, firstSetBit: 0, lastSetBit: 99);
            var nativeText = new NativeText(16, Allocator.Temp);
            try
            {
                Assert.DoesNotThrow(() => new FixedStringSerializer<NativeText>().ReadDelta(reader, ref nativeText));
                Assert.AreEqual(100, nativeText.Length);
                Assert.GreaterOrEqual(nativeText.Capacity, 100);
            }
            finally
            {
                nativeText.Dispose();
            }
        }
    }
}
