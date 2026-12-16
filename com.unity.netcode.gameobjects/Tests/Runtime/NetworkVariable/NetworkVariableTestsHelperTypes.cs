using System;
using System.Collections.Generic;
using Unity.Collections;
using UnityEngine;

namespace Unity.Netcode.RuntimeTests
{
    internal partial class NetVarPermTestComp : NetworkBehaviour
    {
        public NetworkVariable<Vector3> OwnerWritable_Position = new NetworkVariable<Vector3>(Vector3.one, NetworkVariableBase.DefaultReadPerm, NetworkVariableWritePermission.Owner);
        public NetworkVariable<Vector3> ServerWritable_Position = new NetworkVariable<Vector3>(Vector3.one, NetworkVariableBase.DefaultReadPerm, NetworkVariableWritePermission.Server);
        public NetworkVariable<Vector3> OwnerReadWrite_Position = new NetworkVariable<Vector3>(Vector3.one, NetworkVariableReadPermission.Owner, NetworkVariableWritePermission.Owner);
    }

    internal class NetworkVariableMiddleclass<TMiddleclassName> : NetworkVariable<TMiddleclassName>
    {

    }

    internal class NetworkVariableSubclass<TSubclassName> : NetworkVariableMiddleclass<TSubclassName>
    {

    }

    internal partial class NetworkBehaviourWithNetVarArray : NetworkBehaviour
    {
        public NetworkVariable<int> Int0 = new NetworkVariable<int>();
        public NetworkVariable<int> Int1 = new NetworkVariable<int>();
        public NetworkVariable<int> Int2 = new NetworkVariable<int>();
        public NetworkVariable<int> Int3 = new NetworkVariable<int>();
        public NetworkVariable<int> Int4 = new NetworkVariable<int>();
        public NetworkVariable<int>[] AllInts = new NetworkVariable<int>[5];

        public int InitializedFieldCount => NetworkVariableFields.Count;


        private void Awake()
        {
            AllInts[0] = Int0;
            AllInts[1] = Int1;
            AllInts[2] = Int2;
            AllInts[3] = Int3;
            AllInts[4] = Int4;
        }
    }

    internal struct TypeReferencedOnlyInCustomSerialization1 : INetworkSerializeByMemcpy
    {
        public int I;
    }

    internal struct TypeReferencedOnlyInCustomSerialization2 : INetworkSerializeByMemcpy
    {
        public int I;
    }

    internal struct TypeReferencedOnlyInCustomSerialization3 : INetworkSerializeByMemcpy
    {
        public int I;
    }

    internal struct TypeReferencedOnlyInCustomSerialization4 : INetworkSerializeByMemcpy
    {
        public int I;
    }

    internal struct TypeReferencedOnlyInCustomSerialization5 : INetworkSerializeByMemcpy
    {
        public int I;
    }

    internal struct TypeReferencedOnlyInCustomSerialization6 : INetworkSerializeByMemcpy
    {
        public int I;
    }

    // Both T and U are serializable
    [GenerateSerializationForGenericParameter(0)]
    [GenerateSerializationForGenericParameter(1)]
    internal class CustomSerializableClass<TSerializableType1, TSerializableType2>
    {

    }

    // Only U is serializable
    [GenerateSerializationForGenericParameter(1)]
    internal class CustomSerializableBaseClass<TUnserializableType, TSerializableType>
    {

    }

    // T is serializable, passes TypeReferencedOnlyInCustomSerialization3 as U to the subclass, making it serializable
    [GenerateSerializationForGenericParameter(0)]
    internal class CustomSerializableSubclass<TSerializableType> : CustomSerializableBaseClass<TSerializableType, TypeReferencedOnlyInCustomSerialization3>
    {

    }

    // T is serializable, passes TypeReferencedOnlyInCustomSerialization3 as U to the subclass, making it serializable
    [GenerateSerializationForGenericParameter(0)]
    internal class CustomSerializableSubclassWithNativeArray<TSerializableType> : CustomSerializableBaseClass<TSerializableType, NativeArray<TypeReferencedOnlyInCustomSerialization3>>
    {

    }

    internal partial class CustomGenericSerializationTestBehaviour : NetworkBehaviour
    {
        internal CustomSerializableClass<TypeReferencedOnlyInCustomSerialization1, TypeReferencedOnlyInCustomSerialization2> Value1;
        internal CustomSerializableClass<NativeArray<TypeReferencedOnlyInCustomSerialization1>, NativeArray<TypeReferencedOnlyInCustomSerialization2>> Value2;
        internal CustomSerializableSubclass<TypeReferencedOnlyInCustomSerialization4> Value3;
        internal CustomSerializableSubclassWithNativeArray<NativeArray<TypeReferencedOnlyInCustomSerialization4>> Value4;
    }

    [GenerateSerializationForType(typeof(TypeReferencedOnlyInCustomSerialization5))]
    [GenerateSerializationForType(typeof(NativeArray<TypeReferencedOnlyInCustomSerialization5>))]
    internal struct SomeRandomStruct
    {
        [GenerateSerializationForType(typeof(TypeReferencedOnlyInCustomSerialization6))]
        [GenerateSerializationForType(typeof(NativeArray<TypeReferencedOnlyInCustomSerialization6>))]
        public void Foo()
        {

        }
    }

    internal struct TemplatedValueOnlyReferencedByNetworkVariableSubclass<T> : INetworkSerializeByMemcpy
        where T : unmanaged
    {
        public T Value;
    }

    internal enum ByteEnum : byte
    {
        A,
        B,
        C = byte.MaxValue
    }
    internal enum SByteEnum : sbyte
    {
        A,
        B,
        C = sbyte.MaxValue
    }
    internal enum ShortEnum : short
    {
        A,
        B,
        C = short.MaxValue
    }
    internal enum UShortEnum : ushort
    {
        A,
        B,
        C = ushort.MaxValue
    }
    internal enum IntEnum : int
    {
        A,
        B,
        C = int.MaxValue
    }
    internal enum UIntEnum : uint
    {
        A,
        B,
        C = uint.MaxValue
    }
    internal enum LongEnum : long
    {
        A,
        B,
        C = long.MaxValue
    }
    internal enum ULongEnum : ulong
    {
        A,
        B,
        C = ulong.MaxValue
    }

    internal struct HashableNetworkVariableTestStruct : INetworkSerializeByMemcpy, IEquatable<HashableNetworkVariableTestStruct>
    {
        public byte A;
        public short B;
        public ushort C;
        public int D;
        public uint E;
        public long F;
        public ulong G;
        public char H;
        public float I;
        public double J;

        public bool Equals(HashableNetworkVariableTestStruct other)
        {
            return A == other.A && B == other.B && C == other.C && D == other.D && E == other.E && F == other.F && G == other.G && H == other.H && I.Equals(other.I) && J.Equals(other.J);
        }

        public override bool Equals(object obj)
        {
            return obj is HashableNetworkVariableTestStruct other && Equals(other);
        }

        public override int GetHashCode()
        {
            var hashCode = new HashCode();
            hashCode.Add(A);
            hashCode.Add(B);
            hashCode.Add(C);
            hashCode.Add(D);
            hashCode.Add(E);
            hashCode.Add(F);
            hashCode.Add(G);
            hashCode.Add(H);
            hashCode.Add(I);
            hashCode.Add(J);
            return hashCode.ToHashCode();
        }
    }

    internal struct HashMapKeyStruct : INetworkSerializeByMemcpy, IEquatable<HashMapKeyStruct>
    {
        public byte A;
        public short B;
        public ushort C;
        public int D;
        public uint E;
        public long F;
        public ulong G;
        public char H;
        public float I;
        public double J;

        public bool Equals(HashMapKeyStruct other)
        {
            return A == other.A && B == other.B && C == other.C && D == other.D && E == other.E && F == other.F && G == other.G && H == other.H && I.Equals(other.I) && J.Equals(other.J);
        }

        public override string ToString()
        {
            return $"{{A: {A}, B: {B}, C:{C}, D:{D}, E:{E}, F:{F}, G:{G}, H:{H}, I:{I}, J:{J}}}";
        }

        public override bool Equals(object obj)
        {
            return obj is HashMapKeyStruct other && Equals(other);
        }

        public override int GetHashCode()
        {
            var hashCode = new HashCode();
            hashCode.Add(A);
            hashCode.Add(B);
            hashCode.Add(C);
            hashCode.Add(D);
            hashCode.Add(E);
            hashCode.Add(F);
            hashCode.Add(G);
            hashCode.Add(H);
            hashCode.Add(I);
            hashCode.Add(J);
            return hashCode.ToHashCode();
        }
    }

    internal struct HashMapValStruct : INetworkSerializeByMemcpy, IEquatable<HashMapValStruct>
    {
        public byte A;
        public short B;
        public ushort C;
        public int D;
        public uint E;
        public long F;
        public ulong G;
        public char H;
        public float I;
        public double J;

        public bool Equals(HashMapValStruct other)
        {
            return A == other.A && B == other.B && C == other.C && D == other.D && E == other.E && F == other.F && G == other.G && H == other.H && I.Equals(other.I) && J.Equals(other.J);
        }

        public override string ToString()
        {
            return $"{{A: {A}, B: {B}, C:{C}, D:{D}, E:{E}, F:{F}, G:{G}, H:{H}, I:{I}, J:{J}}}";
        }

        public override bool Equals(object obj)
        {
            return obj is HashMapValStruct other && Equals(other);
        }

        public override int GetHashCode()
        {
            var hashCode = new HashCode();
            hashCode.Add(A);
            hashCode.Add(B);
            hashCode.Add(C);
            hashCode.Add(D);
            hashCode.Add(E);
            hashCode.Add(F);
            hashCode.Add(G);
            hashCode.Add(H);
            hashCode.Add(I);
            hashCode.Add(J);
            return hashCode.ToHashCode();
        }
    }

    internal struct NetworkVariableTestStruct : INetworkSerializeByMemcpy
    {
        public byte A;
        public short B;
        public ushort C;
        public int D;
        public uint E;
        public long F;
        public ulong G;
        public bool H;
        public char I;
        public float J;
        public double K;

        private static System.Random s_Random = new System.Random();

        public static NetworkVariableTestStruct GetTestStruct()
        {
            var testStruct = new NetworkVariableTestStruct
            {
                A = (byte)s_Random.Next(),
                B = (short)s_Random.Next(),
                C = (ushort)s_Random.Next(),
                D = s_Random.Next(),
                E = (uint)s_Random.Next(),
                F = ((long)s_Random.Next() << 32) + s_Random.Next(),
                G = ((ulong)s_Random.Next() << 32) + (ulong)s_Random.Next(),
                H = true,
                I = '\u263a',
                J = (float)s_Random.NextDouble(),
                K = s_Random.NextDouble(),
            };

            return testStruct;
        }
    }


    internal class HashableNetworkVariableTestClass : INetworkSerializable, IEquatable<HashableNetworkVariableTestClass>
    {
        public HashableNetworkVariableTestStruct Data;

        public bool Equals(HashableNetworkVariableTestClass other)
        {
            return Data.Equals(other.Data);
        }

        public override bool Equals(object obj)
        {
            return obj is HashableNetworkVariableTestClass other && Equals(other);
        }

        public override int GetHashCode()
        {
            return Data.GetHashCode();
        }

        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
        {
            serializer.SerializeValue(ref Data);
        }
    }

    internal class HashMapKeyClass : INetworkSerializable, IEquatable<HashMapKeyClass>
    {
        public HashMapKeyStruct Data;

        public bool Equals(HashMapKeyClass other)
        {
            return Data.Equals(other.Data);
        }

        public override bool Equals(object obj)
        {
            return obj is HashMapKeyClass other && Equals(other);
        }

        public override string ToString()
        {
            return Data.ToString();
        }

        public override int GetHashCode()
        {
            return Data.GetHashCode();
        }

        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
        {
            serializer.SerializeValue(ref Data);
        }
    }

    internal class HashMapValClass : INetworkSerializable, IEquatable<HashMapValClass>
    {
        public HashMapValStruct Data;

        public bool Equals(HashMapValClass other)
        {
            return Data.Equals(other.Data);
        }

        public override string ToString()
        {
            return Data.ToString();
        }

        public override bool Equals(object obj)
        {
            return obj is HashMapValClass other && Equals(other);
        }

        public override int GetHashCode()
        {
            return Data.GetHashCode();
        }

        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
        {
            serializer.SerializeValue(ref Data);
        }
    }

    internal class NetworkVariableTestClass : INetworkSerializable, IEquatable<NetworkVariableTestClass>
    {
        public NetworkVariableTestStruct Data;

        public bool Equals(NetworkVariableTestClass other)
        {
            return NetworkVariableSerialization<NetworkVariableTestStruct>.AreEqual(ref Data, ref other.Data);
        }

        public override bool Equals(object obj)
        {
            return obj is NetworkVariableTestClass other && Equals(other);
        }

        // This type is not used for hashing, we just need to implement IEquatable to verify lists match.
        public override int GetHashCode()
        {
            return 0;
        }

        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
        {
            serializer.SerializeValue(ref Data);
        }
    }


    // The ILPP code for NetworkVariables to determine how to serialize them relies on them existing as fields of a NetworkBehaviour to find them.
    // Some of the tests below create NetworkVariables on the stack, so this class is here just to make sure the relevant types are all accounted for.
    internal partial class NetVarILPPClassForTests : NetworkBehaviour
    {
        internal NetworkVariable<byte> ByteVar;
        internal NetworkVariable<NativeArray<byte>> ByteArrayVar;
        internal NetworkVariable<List<byte>> ByteManagedListVar;
        internal NetworkVariable<HashSet<byte>> ByteManagedHashSetVar;
#if UNITY_NETCODE_NATIVE_COLLECTION_SUPPORT
        internal NetworkVariable<NativeList<byte>> ByteListVar;
        internal NetworkVariable<NativeHashSet<byte>> ByteHashSetVar;
        internal NetworkVariable<NativeHashMap<byte, byte>> ByteByteHashMapVar;
        internal NetworkVariable<NativeHashMap<ulong, byte>> ULongByteHashMapVar;
        internal NetworkVariable<NativeHashMap<Vector2, byte>> Vector2ByteHashMapVar;
        internal NetworkVariable<NativeHashMap<HashMapKeyStruct, byte>> HashMapKeyStructByteHashMapVar;
#endif
        internal NetworkVariable<Dictionary<byte, byte>> ByteByteDictionaryVar;
        internal NetworkVariable<Dictionary<ulong, byte>> ULongByteDictionaryVar;
        internal NetworkVariable<Dictionary<Vector2, byte>> Vector2ByteDictionaryVar;
        internal NetworkVariable<Dictionary<HashMapKeyClass, byte>> HashMapKeyClassByteDictionaryVar;

        internal NetworkVariable<sbyte> SbyteVar;
        internal NetworkVariable<NativeArray<sbyte>> SbyteArrayVar;
        internal NetworkVariable<List<sbyte>> SbyteManagedListVar;
        internal NetworkVariable<HashSet<sbyte>> SbyteManagedHashSetVar;
#if UNITY_NETCODE_NATIVE_COLLECTION_SUPPORT
        internal NetworkVariable<NativeList<sbyte>> SbyteListVar;
        internal NetworkVariable<NativeHashSet<sbyte>> SbyteHashSetVar;
        internal NetworkVariable<NativeHashMap<byte, sbyte>> ByteSbyteHashMapVar;
        internal NetworkVariable<NativeHashMap<ulong, sbyte>> ULongSbyteHashMapVar;
        internal NetworkVariable<NativeHashMap<Vector2, sbyte>> Vector2SbyteHashMapVar;
        internal NetworkVariable<NativeHashMap<HashMapKeyStruct, sbyte>> HashMapKeyStructSbyteHashMapVar;
#endif
        internal NetworkVariable<Dictionary<byte, sbyte>> ByteSbyteDictionaryVar;
        internal NetworkVariable<Dictionary<ulong, sbyte>> ULongSbyteDictionaryVar;
        internal NetworkVariable<Dictionary<Vector2, sbyte>> Vector2SbyteDictionaryVar;
        internal NetworkVariable<Dictionary<HashMapKeyClass, sbyte>> HashMapKeyClassSbyteDictionaryVar;

        internal NetworkVariable<short> ShortVar;
        internal NetworkVariable<NativeArray<short>> ShortArrayVar;
        internal NetworkVariable<List<short>> ShortManagedListVar;
        internal NetworkVariable<HashSet<short>> ShortManagedHashSetVar;
#if UNITY_NETCODE_NATIVE_COLLECTION_SUPPORT
        internal NetworkVariable<NativeList<short>> ShortListVar;
        internal NetworkVariable<NativeHashSet<short>> ShortHashSetVar;
        internal NetworkVariable<NativeHashMap<byte, short>> ByteShortHashMapVar;
        internal NetworkVariable<NativeHashMap<ulong, short>> ULongShortHashMapVar;
        internal NetworkVariable<NativeHashMap<Vector2, short>> Vector2ShortHashMapVar;
        internal NetworkVariable<NativeHashMap<HashMapKeyStruct, short>> HashMapKeyStructShortHashMapVar;
#endif
        internal NetworkVariable<Dictionary<byte, short>> ByteShortDictionaryVar;
        internal NetworkVariable<Dictionary<ulong, short>> ULongShortDictionaryVar;
        internal NetworkVariable<Dictionary<Vector2, short>> Vector2ShortDictionaryVar;
        internal NetworkVariable<Dictionary<HashMapKeyClass, short>> HashMapKeyClassShortDictionaryVar;

        internal NetworkVariable<ushort> UshortVar;
        internal NetworkVariable<NativeArray<ushort>> UshortArrayVar;
        internal NetworkVariable<List<ushort>> UshortManagedListVar;
        internal NetworkVariable<HashSet<ushort>> UshortManagedHashSetVar;
#if UNITY_NETCODE_NATIVE_COLLECTION_SUPPORT
        internal NetworkVariable<NativeList<ushort>> UshortListVar;
        internal NetworkVariable<NativeHashSet<ushort>> UshortHashSetVar;
        internal NetworkVariable<NativeHashMap<byte, ushort>> ByteUshortHashMapVar;
        internal NetworkVariable<NativeHashMap<ulong, ushort>> ULongUshortHashMapVar;
        internal NetworkVariable<NativeHashMap<Vector2, ushort>> Vector2UshortHashMapVar;
        internal NetworkVariable<NativeHashMap<HashMapKeyStruct, ushort>> HashMapKeyStructUshortHashMapVar;
#endif
        internal NetworkVariable<Dictionary<byte, ushort>> ByteUshortDictionaryVar;
        internal NetworkVariable<Dictionary<ulong, ushort>> ULongUshortDictionaryVar;
        internal NetworkVariable<Dictionary<Vector2, ushort>> Vector2UshortDictionaryVar;
        internal NetworkVariable<Dictionary<HashMapKeyClass, ushort>> HashMapKeyClassUshortDictionaryVar;

        internal NetworkVariable<int> IntVar;
        internal NetworkVariable<NativeArray<int>> IntArrayVar;
        internal NetworkVariable<List<int>> IntManagedListVar;
        internal NetworkVariable<HashSet<int>> IntManagedHashSetVar;
#if UNITY_NETCODE_NATIVE_COLLECTION_SUPPORT
        internal NetworkVariable<NativeList<int>> IntListVar;
        internal NetworkVariable<NativeHashSet<int>> IntHashSetVar;
        internal NetworkVariable<NativeHashMap<byte, int>> ByteIntHashMapVar;
        internal NetworkVariable<NativeHashMap<ulong, int>> ULongIntHashMapVar;
        internal NetworkVariable<NativeHashMap<Vector2, int>> Vector2IntHashMapVar;
        internal NetworkVariable<NativeHashMap<HashMapKeyStruct, int>> HashMapKeyStructIntHashMapVar;
#endif
        internal NetworkVariable<Dictionary<byte, int>> ByteIntDictionaryVar;
        internal NetworkVariable<Dictionary<ulong, int>> ULongIntDictionaryVar;
        internal NetworkVariable<Dictionary<Vector2, int>> Vector2IntDictionaryVar;
        internal NetworkVariable<Dictionary<HashMapKeyClass, int>> HashMapKeyClassIntDictionaryVar;

        internal NetworkVariable<uint> UintVar;
        internal NetworkVariable<NativeArray<uint>> UintArrayVar;
        internal NetworkVariable<List<uint>> UintManagedListVar;
        internal NetworkVariable<HashSet<uint>> UintManagedHashSetVar;
#if UNITY_NETCODE_NATIVE_COLLECTION_SUPPORT
        internal NetworkVariable<NativeList<uint>> UintListVar;
        internal NetworkVariable<NativeHashSet<uint>> UintHashSetVar;
        internal NetworkVariable<NativeHashMap<byte, uint>> ByteUintHashMapVar;
        internal NetworkVariable<NativeHashMap<ulong, uint>> ULongUintHashMapVar;
        internal NetworkVariable<NativeHashMap<Vector2, uint>> Vector2UintHashMapVar;
        internal NetworkVariable<NativeHashMap<HashMapKeyStruct, uint>> HashMapKeyStructUintHashMapVar;
#endif
        internal NetworkVariable<Dictionary<byte, uint>> ByteUintDictionaryVar;
        internal NetworkVariable<Dictionary<ulong, uint>> ULongUintDictionaryVar;
        internal NetworkVariable<Dictionary<Vector2, uint>> Vector2UintDictionaryVar;
        internal NetworkVariable<Dictionary<HashMapKeyClass, uint>> HashMapKeyClassUintDictionaryVar;

        internal NetworkVariable<long> LongVar;
        internal NetworkVariable<NativeArray<long>> LongArrayVar;
        internal NetworkVariable<List<long>> LongManagedListVar;
        internal NetworkVariable<HashSet<long>> LongManagedHashSetVar;
#if UNITY_NETCODE_NATIVE_COLLECTION_SUPPORT
        internal NetworkVariable<NativeList<long>> LongListVar;
        internal NetworkVariable<NativeHashSet<long>> LongHashSetVar;
        internal NetworkVariable<NativeHashMap<byte, long>> ByteLongHashMapVar;
        internal NetworkVariable<NativeHashMap<ulong, long>> ULongLongHashMapVar;
        internal NetworkVariable<NativeHashMap<Vector2, long>> Vector2LongHashMapVar;
        internal NetworkVariable<NativeHashMap<HashMapKeyStruct, long>> HashMapKeyStructLongHashMapVar;
#endif
        internal NetworkVariable<Dictionary<byte, long>> ByteLongDictionaryVar;
        internal NetworkVariable<Dictionary<ulong, long>> ULongLongDictionaryVar;
        internal NetworkVariable<Dictionary<Vector2, long>> Vector2LongDictionaryVar;
        internal NetworkVariable<Dictionary<HashMapKeyClass, long>> HashMapKeyClassLongDictionaryVar;

        internal NetworkVariable<ulong> UlongVar;
        internal NetworkVariable<NativeArray<ulong>> UlongArrayVar;
        internal NetworkVariable<List<ulong>> UlongManagedListVar;
        internal NetworkVariable<HashSet<ulong>> UlongManagedHashSetVar;
#if UNITY_NETCODE_NATIVE_COLLECTION_SUPPORT
        internal NetworkVariable<NativeList<ulong>> UlongListVar;
        internal NetworkVariable<NativeHashSet<ulong>> UlongHashSetVar;
        internal NetworkVariable<NativeHashMap<byte, ulong>> ByteUlongHashMapVar;
        internal NetworkVariable<NativeHashMap<ulong, ulong>> ULongUlongHashMapVar;
        internal NetworkVariable<NativeHashMap<Vector2, ulong>> Vector2UlongHashMapVar;
        internal NetworkVariable<NativeHashMap<HashMapKeyStruct, ulong>> HashMapKeyStructUlongHashMapVar;
#endif
        internal NetworkVariable<Dictionary<byte, ulong>> ByteUlongDictionaryVar;
        internal NetworkVariable<Dictionary<ulong, ulong>> ULongUlongDictionaryVar;
        internal NetworkVariable<Dictionary<Vector2, ulong>> Vector2UlongDictionaryVar;
        internal NetworkVariable<Dictionary<HashMapKeyClass, ulong>> HashMapKeyClassUlongDictionaryVar;

        internal NetworkVariable<bool> BoolVar;
        internal NetworkVariable<NativeArray<bool>> BoolArrayVar;
        internal NetworkVariable<List<bool>> BoolManagedListVar;
        internal NetworkVariable<HashSet<bool>> BoolManagedHashSetVar;
#if UNITY_NETCODE_NATIVE_COLLECTION_SUPPORT
        internal NetworkVariable<NativeList<bool>> BoolListVar;
        internal NetworkVariable<NativeHashSet<bool>> BoolHashSetVar;
        internal NetworkVariable<NativeHashMap<byte, bool>> ByteBoolHashMapVar;
        internal NetworkVariable<NativeHashMap<ulong, bool>> ULongBoolHashMapVar;
        internal NetworkVariable<NativeHashMap<Vector2, bool>> Vector2BoolHashMapVar;
        internal NetworkVariable<NativeHashMap<HashMapKeyStruct, bool>> HashMapKeyStructBoolHashMapVar;
#endif
        internal NetworkVariable<Dictionary<byte, bool>> ByteBoolDictionaryVar;
        internal NetworkVariable<Dictionary<ulong, bool>> ULongBoolDictionaryVar;
        internal NetworkVariable<Dictionary<Vector2, bool>> Vector2BoolDictionaryVar;
        internal NetworkVariable<Dictionary<HashMapKeyClass, bool>> HashMapKeyClassBoolDictionaryVar;

        internal NetworkVariable<char> CharVar;
        internal NetworkVariable<NativeArray<char>> CharArrayVar;
        internal NetworkVariable<List<char>> CharManagedListVar;
        internal NetworkVariable<HashSet<char>> CharManagedHashSetVar;
#if UNITY_NETCODE_NATIVE_COLLECTION_SUPPORT
        internal NetworkVariable<NativeList<char>> CharListVar;
        internal NetworkVariable<NativeHashSet<char>> CharHashSetVar;
        internal NetworkVariable<NativeHashMap<byte, char>> ByteCharHashMapVar;
        internal NetworkVariable<NativeHashMap<ulong, char>> ULongCharHashMapVar;
        internal NetworkVariable<NativeHashMap<Vector2, char>> Vector2CharHashMapVar;
        internal NetworkVariable<NativeHashMap<HashMapKeyStruct, char>> HashMapKeyStructCharHashMapVar;
#endif
        internal NetworkVariable<Dictionary<byte, char>> ByteCharDictionaryVar;
        internal NetworkVariable<Dictionary<ulong, char>> ULongCharDictionaryVar;
        internal NetworkVariable<Dictionary<Vector2, char>> Vector2CharDictionaryVar;
        internal NetworkVariable<Dictionary<HashMapKeyClass, char>> HashMapKeyClassCharDictionaryVar;

        internal NetworkVariable<float> FloatVar;
        internal NetworkVariable<NativeArray<float>> FloatArrayVar;
        internal NetworkVariable<List<float>> FloatManagedListVar;
        internal NetworkVariable<HashSet<float>> FloatManagedHashSetVar;
#if UNITY_NETCODE_NATIVE_COLLECTION_SUPPORT
        internal NetworkVariable<NativeList<float>> FloatListVar;
        internal NetworkVariable<NativeHashSet<float>> FloatHashSetVar;
        internal NetworkVariable<NativeHashMap<byte, float>> ByteFloatHashMapVar;
        internal NetworkVariable<NativeHashMap<ulong, float>> ULongFloatHashMapVar;
        internal NetworkVariable<NativeHashMap<Vector2, float>> Vector2FloatHashMapVar;
        internal NetworkVariable<NativeHashMap<HashMapKeyStruct, float>> HashMapKeyStructFloatHashMapVar;
#endif
        internal NetworkVariable<Dictionary<byte, float>> ByteFloatDictionaryVar;
        internal NetworkVariable<Dictionary<ulong, float>> ULongFloatDictionaryVar;
        internal NetworkVariable<Dictionary<Vector2, float>> Vector2FloatDictionaryVar;
        internal NetworkVariable<Dictionary<HashMapKeyClass, float>> HashMapKeyClassFloatDictionaryVar;

        internal NetworkVariable<double> DoubleVar;
        internal NetworkVariable<NativeArray<double>> DoubleArrayVar;
        internal NetworkVariable<List<double>> DoubleManagedListVar;
        internal NetworkVariable<HashSet<double>> DoubleManagedHashSetVar;
#if UNITY_NETCODE_NATIVE_COLLECTION_SUPPORT
        internal NetworkVariable<NativeList<double>> DoubleListVar;
        internal NetworkVariable<NativeHashSet<double>> DoubleHashSetVar;
        internal NetworkVariable<NativeHashMap<byte, double>> ByteDoubleHashMapVar;
        internal NetworkVariable<NativeHashMap<ulong, double>> ULongDoubleHashMapVar;
        internal NetworkVariable<NativeHashMap<Vector2, double>> Vector2DoubleHashMapVar;
        internal NetworkVariable<NativeHashMap<HashMapKeyStruct, double>> HashMapKeyStructDoubleHashMapVar;
#endif
        internal NetworkVariable<Dictionary<byte, double>> ByteDoubleDictionaryVar;
        internal NetworkVariable<Dictionary<ulong, double>> ULongDoubleDictionaryVar;
        internal NetworkVariable<Dictionary<Vector2, double>> Vector2DoubleDictionaryVar;
        internal NetworkVariable<Dictionary<HashMapKeyClass, double>> HashMapKeyClassDoubleDictionaryVar;

        internal NetworkVariable<ByteEnum> ByteEnumVar;
        internal NetworkVariable<NativeArray<ByteEnum>> ByteEnumArrayVar;
        internal NetworkVariable<List<ByteEnum>> ByteEnumManagedListVar;
#if UNITY_NETCODE_NATIVE_COLLECTION_SUPPORT
        internal NetworkVariable<NativeList<ByteEnum>> ByteEnumListVar;
#endif
        internal NetworkVariable<SByteEnum> SByteEnumVar;
        internal NetworkVariable<NativeArray<SByteEnum>> SByteEnumArrayVar;
        internal NetworkVariable<List<SByteEnum>> SByteEnumManagedListVar;
#if UNITY_NETCODE_NATIVE_COLLECTION_SUPPORT
        internal NetworkVariable<NativeList<SByteEnum>> SByteEnumListVar;
#endif
        internal NetworkVariable<ShortEnum> ShortEnumVar;
        internal NetworkVariable<NativeArray<ShortEnum>> ShortEnumArrayVar;
        internal NetworkVariable<List<ShortEnum>> ShortEnumManagedListVar;
#if UNITY_NETCODE_NATIVE_COLLECTION_SUPPORT
        internal NetworkVariable<NativeList<ShortEnum>> ShortEnumListVar;
#endif
        internal NetworkVariable<UShortEnum> UShortEnumVar;
        internal NetworkVariable<NativeArray<UShortEnum>> UShortEnumArrayVar;
        internal NetworkVariable<List<UShortEnum>> UShortEnumManagedListVar;
#if UNITY_NETCODE_NATIVE_COLLECTION_SUPPORT
        internal NetworkVariable<NativeList<UShortEnum>> UShortEnumListVar;
#endif
        internal NetworkVariable<IntEnum> IntEnumVar;
        internal NetworkVariable<NativeArray<IntEnum>> IntEnumArrayVar;
        internal NetworkVariable<List<IntEnum>> IntEnumManagedListVar;
#if UNITY_NETCODE_NATIVE_COLLECTION_SUPPORT
        internal NetworkVariable<NativeList<IntEnum>> IntEnumListVar;
#endif
        internal NetworkVariable<UIntEnum> UIntEnumVar;
        internal NetworkVariable<NativeArray<UIntEnum>> UIntEnumArrayVar;
        internal NetworkVariable<List<UIntEnum>> UIntEnumManagedListVar;
#if UNITY_NETCODE_NATIVE_COLLECTION_SUPPORT
        internal NetworkVariable<NativeList<UIntEnum>> UIntEnumListVar;
#endif
        internal NetworkVariable<LongEnum> LongEnumVar;
        internal NetworkVariable<NativeArray<LongEnum>> LongEnumArrayVar;
        internal NetworkVariable<List<LongEnum>> LongEnumManagedListVar;
#if UNITY_NETCODE_NATIVE_COLLECTION_SUPPORT
        internal NetworkVariable<NativeList<LongEnum>> LongEnumListVar;
#endif
        internal NetworkVariable<ULongEnum> ULongEnumVar;
        internal NetworkVariable<NativeArray<ULongEnum>> ULongEnumArrayVar;
        internal NetworkVariable<List<ULongEnum>> ULongEnumManagedListVar;
#if UNITY_NETCODE_NATIVE_COLLECTION_SUPPORT
        internal NetworkVariable<NativeList<ULongEnum>> ULongEnumListVar;
#endif
        internal NetworkVariable<Vector2> Vector2Var;
        internal NetworkVariable<NativeArray<Vector2>> Vector2ArrayVar;
        internal NetworkVariable<List<Vector2>> Vector2ManagedListVar;
        internal NetworkVariable<HashSet<Vector2>> Vector2ManagedHashSetVar;
#if UNITY_NETCODE_NATIVE_COLLECTION_SUPPORT
        internal NetworkVariable<NativeList<Vector2>> Vector2ListVar;
        internal NetworkVariable<NativeHashSet<Vector2>> Vector2HashSetVar;
        internal NetworkVariable<NativeHashMap<byte, Vector2>> ByteVector2HashMapVar;
        internal NetworkVariable<NativeHashMap<ulong, Vector2>> ULongVector2HashMapVar;
        internal NetworkVariable<NativeHashMap<Vector2, Vector2>> Vector2Vector2HashMapVar;
        internal NetworkVariable<NativeHashMap<HashMapKeyStruct, Vector2>> HashMapKeyStructVector2HashMapVar;
#endif
        internal NetworkVariable<Dictionary<byte, Vector2>> ByteVector2DictionaryVar;
        internal NetworkVariable<Dictionary<ulong, Vector2>> ULongVector2DictionaryVar;
        internal NetworkVariable<Dictionary<Vector2, Vector2>> Vector2Vector2DictionaryVar;
        internal NetworkVariable<Dictionary<HashMapKeyClass, Vector2>> HashMapKeyClassVector2DictionaryVar;

        internal NetworkVariable<Vector3> Vector3Var;
        internal NetworkVariable<NativeArray<Vector3>> Vector3ArrayVar;
        internal NetworkVariable<List<Vector3>> Vector3ManagedListVar;
        internal NetworkVariable<HashSet<Vector3>> Vector3ManagedHashSetVar;
#if UNITY_NETCODE_NATIVE_COLLECTION_SUPPORT
        internal NetworkVariable<NativeList<Vector3>> Vector3ListVar;
        internal NetworkVariable<NativeHashSet<Vector3>> Vector3HashSetVar;
        internal NetworkVariable<NativeHashMap<byte, Vector3>> ByteVector3HashMapVar;
        internal NetworkVariable<NativeHashMap<ulong, Vector3>> ULongVector3HashMapVar;
        internal NetworkVariable<NativeHashMap<Vector2, Vector3>> Vector2Vector3HashMapVar;
        internal NetworkVariable<NativeHashMap<HashMapKeyStruct, Vector3>> HashMapKeyStructVector3HashMapVar;
#endif
        internal NetworkVariable<Dictionary<byte, Vector3>> ByteVector3DictionaryVar;
        internal NetworkVariable<Dictionary<ulong, Vector3>> ULongVector3DictionaryVar;
        internal NetworkVariable<Dictionary<Vector2, Vector3>> Vector2Vector3DictionaryVar;
        internal NetworkVariable<Dictionary<HashMapKeyClass, Vector3>> HashMapKeyClassVector3DictionaryVar;

        internal NetworkVariable<Vector2Int> Vector2IntVar;
        internal NetworkVariable<NativeArray<Vector2Int>> Vector2IntArrayVar;
        internal NetworkVariable<List<Vector2Int>> Vector2IntManagedListVar;
        internal NetworkVariable<HashSet<Vector2Int>> Vector2IntManagedHashSetVar;
#if UNITY_NETCODE_NATIVE_COLLECTION_SUPPORT
        internal NetworkVariable<NativeList<Vector2Int>> Vector2IntListVar;
        internal NetworkVariable<NativeHashSet<Vector2Int>> Vector2IntHashSetVar;
        internal NetworkVariable<NativeHashMap<byte, Vector2Int>> ByteVector2IntHashMapVar;
        internal NetworkVariable<NativeHashMap<ulong, Vector2Int>> ULongVector2IntHashMapVar;
        internal NetworkVariable<NativeHashMap<Vector2, Vector2Int>> Vector2Vector2IntHashMapVar;
        internal NetworkVariable<NativeHashMap<HashMapKeyStruct, Vector2Int>> HashMapKeyStructVector2IntHashMapVar;
#endif
        internal NetworkVariable<Dictionary<byte, Vector2Int>> ByteVector2IntDictionaryVar;
        internal NetworkVariable<Dictionary<ulong, Vector2Int>> ULongVector2IntDictionaryVar;
        internal NetworkVariable<Dictionary<Vector2, Vector2Int>> Vector2Vector2IntDictionaryVar;
        internal NetworkVariable<Dictionary<HashMapKeyClass, Vector2Int>> HashMapKeyClassVector2IntDictionaryVar;

        internal NetworkVariable<Vector3Int> Vector3IntVar;
        internal NetworkVariable<NativeArray<Vector3Int>> Vector3IntArrayVar;
        internal NetworkVariable<List<Vector3Int>> Vector3IntManagedListVar;
        internal NetworkVariable<HashSet<Vector3Int>> Vector3IntManagedHashSetVar;
#if UNITY_NETCODE_NATIVE_COLLECTION_SUPPORT
        internal NetworkVariable<NativeList<Vector3Int>> Vector3IntListVar;
        internal NetworkVariable<NativeHashSet<Vector3Int>> Vector3IntHashSetVar;
        internal NetworkVariable<NativeHashMap<byte, Vector3Int>> ByteVector3IntHashMapVar;
        internal NetworkVariable<NativeHashMap<ulong, Vector3Int>> ULongVector3IntHashMapVar;
        internal NetworkVariable<NativeHashMap<Vector2, Vector3Int>> Vector2Vector3IntHashMapVar;
        internal NetworkVariable<NativeHashMap<HashMapKeyStruct, Vector3Int>> HashMapKeyStructVector3IntHashMapVar;
#endif
        internal NetworkVariable<Dictionary<byte, Vector3Int>> ByteVector3IntDictionaryVar;
        internal NetworkVariable<Dictionary<ulong, Vector3Int>> ULongVector3IntDictionaryVar;
        internal NetworkVariable<Dictionary<Vector2, Vector3Int>> Vector2Vector3IntDictionaryVar;
        internal NetworkVariable<Dictionary<HashMapKeyClass, Vector3Int>> HashMapKeyClassVector3IntDictionaryVar;

        internal NetworkVariable<Vector4> Vector4Var;
        internal NetworkVariable<NativeArray<Vector4>> Vector4ArrayVar;
        internal NetworkVariable<List<Vector4>> Vector4ManagedListVar;
        internal NetworkVariable<HashSet<Vector4>> Vector4ManagedHashSetVar;
#if UNITY_NETCODE_NATIVE_COLLECTION_SUPPORT
        internal NetworkVariable<NativeList<Vector4>> Vector4ListVar;
        internal NetworkVariable<NativeHashSet<Vector4>> Vector4HashSetVar;
        internal NetworkVariable<NativeHashMap<byte, Vector4>> ByteVector4HashMapVar;
        internal NetworkVariable<NativeHashMap<ulong, Vector4>> ULongVector4HashMapVar;
        internal NetworkVariable<NativeHashMap<Vector2, Vector4>> Vector2Vector4HashMapVar;
        internal NetworkVariable<NativeHashMap<HashMapKeyStruct, Vector4>> HashMapKeyStructVector4HashMapVar;
#endif
        internal NetworkVariable<Dictionary<byte, Vector4>> ByteVector4DictionaryVar;
        internal NetworkVariable<Dictionary<ulong, Vector4>> ULongVector4DictionaryVar;
        internal NetworkVariable<Dictionary<Vector2, Vector4>> Vector2Vector4DictionaryVar;
        internal NetworkVariable<Dictionary<HashMapKeyClass, Vector4>> HashMapKeyClassVector4DictionaryVar;

        internal NetworkVariable<Quaternion> QuaternionVar;
        internal NetworkVariable<NativeArray<Quaternion>> QuaternionArrayVar;
        internal NetworkVariable<List<Quaternion>> QuaternionManagedListVar;
        internal NetworkVariable<HashSet<Quaternion>> QuaternionManagedHashSetVar;
#if UNITY_NETCODE_NATIVE_COLLECTION_SUPPORT
        internal NetworkVariable<NativeList<Quaternion>> QuaternionListVar;
        internal NetworkVariable<NativeHashSet<Quaternion>> QuaternionHashSetVar;
        internal NetworkVariable<NativeHashMap<byte, Quaternion>> ByteQuaternionHashMapVar;
        internal NetworkVariable<NativeHashMap<ulong, Quaternion>> ULongQuaternionHashMapVar;
        internal NetworkVariable<NativeHashMap<Vector2, Quaternion>> Vector2QuaternionHashMapVar;
        internal NetworkVariable<NativeHashMap<HashMapKeyStruct, Quaternion>> HashMapKeyStructQuaternionHashMapVar;
#endif
        internal NetworkVariable<Dictionary<byte, Quaternion>> ByteQuaternionDictionaryVar;
        internal NetworkVariable<Dictionary<ulong, Quaternion>> ULongQuaternionDictionaryVar;
        internal NetworkVariable<Dictionary<Vector2, Quaternion>> Vector2QuaternionDictionaryVar;
        internal NetworkVariable<Dictionary<HashMapKeyClass, Quaternion>> HashMapKeyClassQuaternionDictionaryVar;

        internal NetworkVariable<Pose> PoseVar;
        internal NetworkVariable<NativeArray<Pose>> PoseArrayVar;
        internal NetworkVariable<List<Pose>> PoseManagedListVar;
        internal NetworkVariable<HashSet<Pose>> PoseManagedHashSetVar;
#if UNITY_NETCODE_NATIVE_COLLECTION_SUPPORT
        internal NetworkVariable<NativeList<Pose>> PoseListVar;
        internal NetworkVariable<NativeHashSet<Pose>> PoseHashSetVar;
        internal NetworkVariable<NativeHashMap<byte, Pose>> BytePoseHashMapVar;
        internal NetworkVariable<NativeHashMap<ulong, Pose>> ULongPoseHashMapVar;
        internal NetworkVariable<NativeHashMap<Vector2, Pose>> Vector2PoseHashMapVar;
        internal NetworkVariable<NativeHashMap<HashMapKeyStruct, Pose>> HashMapKeyStructPoseHashMapVar;
#endif
        internal NetworkVariable<Dictionary<byte, Pose>> BytePoseDictionaryVar;
        internal NetworkVariable<Dictionary<ulong, Pose>> ULongPoseDictionaryVar;
        internal NetworkVariable<Dictionary<Vector2, Pose>> Vector2PoseDictionaryVar;
        internal NetworkVariable<Dictionary<HashMapKeyClass, Pose>> HashMapKeyClassPoseDictionaryVar;

        internal NetworkVariable<Color> ColorVar;
        internal NetworkVariable<NativeArray<Color>> ColorArrayVar;
        internal NetworkVariable<List<Color>> ColorManagedListVar;
#if UNITY_NETCODE_NATIVE_COLLECTION_SUPPORT
        internal NetworkVariable<NativeList<Color>> ColorListVar;
#endif
        internal NetworkVariable<Color32> Color32Var;
        internal NetworkVariable<NativeArray<Color32>> Color32ArrayVar;
        internal NetworkVariable<List<Color32>> Color32ManagedListVar;
#if UNITY_NETCODE_NATIVE_COLLECTION_SUPPORT
        internal NetworkVariable<NativeList<Color32>> Color32ListVar;
#endif
        internal NetworkVariable<Ray> RayVar;
        internal NetworkVariable<NativeArray<Ray>> RayArrayVar;
        internal NetworkVariable<List<Ray>> RayManagedListVar;
#if UNITY_NETCODE_NATIVE_COLLECTION_SUPPORT
        internal NetworkVariable<NativeList<Ray>> RayListVar;
#endif
        internal NetworkVariable<Ray2D> Ray2DVar;
        internal NetworkVariable<NativeArray<Ray2D>> Ray2DArrayVar;
        internal NetworkVariable<List<Ray2D>> Ray2DManagedListVar;
#if UNITY_NETCODE_NATIVE_COLLECTION_SUPPORT
        internal NetworkVariable<NativeList<Ray2D>> Ray2DListVar;
#endif
        internal NetworkVariable<NetworkVariableTestStruct> TestStructVar;
        internal NetworkVariable<NativeArray<NetworkVariableTestStruct>> TestStructArrayVar;
        internal NetworkVariable<List<NetworkVariableTestClass>> TestStructManagedListVar;
        internal NetworkVariable<HashSet<HashableNetworkVariableTestClass>> TestStructManagedHashSetVar;
#if UNITY_NETCODE_NATIVE_COLLECTION_SUPPORT
        internal NetworkVariable<NativeList<NetworkVariableTestStruct>> TestStructListVar;
        internal NetworkVariable<NativeHashSet<HashableNetworkVariableTestStruct>> TestStructHashSetVar;
        internal NetworkVariable<NativeHashMap<byte, HashMapValStruct>> ByteTestStructHashMapVar;
        internal NetworkVariable<NativeHashMap<ulong, HashMapValStruct>> ULongTestStructHashMapVar;
        internal NetworkVariable<NativeHashMap<Vector2, HashMapValStruct>> Vector2TestStructHashMapVar;
        internal NetworkVariable<NativeHashMap<HashMapKeyStruct, HashMapValStruct>> HashMapKeyStructTestStructHashMapVar;
#endif
        internal NetworkVariable<Dictionary<byte, HashMapValClass>> ByteTestStructDictionaryVar;
        internal NetworkVariable<Dictionary<ulong, HashMapValClass>> ULongTestStructDictionaryVar;
        internal NetworkVariable<Dictionary<Vector2, HashMapValClass>> Vector2TestStructDictionaryVar;
        internal NetworkVariable<Dictionary<HashMapKeyClass, HashMapValClass>> HashMapKeyClassTestStructDictionaryVar;


        internal NetworkVariable<FixedString32Bytes> FixedStringVar;
        internal NetworkVariable<NativeArray<FixedString32Bytes>> FixedStringArrayVar;
        internal NetworkVariable<List<FixedString32Bytes>> FixedStringManagedListVar;
        internal NetworkVariable<HashSet<FixedString32Bytes>> FixedStringManagedHashSetVar;
#if UNITY_NETCODE_NATIVE_COLLECTION_SUPPORT
        internal NetworkVariable<NativeList<FixedString32Bytes>> FixedStringListVar;
        internal NetworkVariable<NativeHashSet<FixedString32Bytes>> FixedStringHashSetVar;
        internal NetworkVariable<NativeHashMap<byte, FixedString32Bytes>> ByteFixedStringHashMapVar;
        internal NetworkVariable<NativeHashMap<ulong, FixedString32Bytes>> ULongFixedStringHashMapVar;
        internal NetworkVariable<NativeHashMap<Vector2, FixedString32Bytes>> Vector2FixedStringHashMapVar;
        internal NetworkVariable<NativeHashMap<HashMapKeyStruct, FixedString32Bytes>> HashMapKeyStructFixedStringHashMapVar;
#endif
        internal NetworkVariable<Dictionary<byte, FixedString32Bytes>> ByteFixedStringDictionaryVar;
        internal NetworkVariable<Dictionary<ulong, FixedString32Bytes>> ULongFixedStringDictionaryVar;
        internal NetworkVariable<Dictionary<Vector2, FixedString32Bytes>> Vector2FixedStringDictionaryVar;
        internal NetworkVariable<Dictionary<HashMapKeyClass, FixedString32Bytes>> HashMapKeyClassFixedStringDictionaryVar;


        internal NetworkVariable<UnmanagedNetworkSerializableType> UnmanagedNetworkSerializableTypeVar;
        internal NetworkVariable<HashSet<UnmanagedNetworkSerializableType>> UnmanagedNetworkSerializableManagedHashSetVar;
#if UNITY_NETCODE_NATIVE_COLLECTION_SUPPORT
        internal NetworkVariable<NativeList<UnmanagedNetworkSerializableType>> UnmanagedNetworkSerializableListVar;
        internal NetworkVariable<NativeHashSet<UnmanagedNetworkSerializableType>> UnmanagedNetworkSerializableHashSetVar;
        internal NetworkVariable<NativeHashMap<byte, UnmanagedNetworkSerializableType>> ByteUnmanagedNetworkSerializableHashMapVar;
        internal NetworkVariable<NativeHashMap<ulong, UnmanagedNetworkSerializableType>> ULongUnmanagedNetworkSerializableHashMapVar;
        internal NetworkVariable<NativeHashMap<Vector2, UnmanagedNetworkSerializableType>> Vector2UnmanagedNetworkSerializableHashMapVar;
        internal NetworkVariable<NativeHashMap<HashMapKeyStruct, UnmanagedNetworkSerializableType>> HashMapKeyStructUnmanagedNetworkSerializableHashMapVar;
#endif
        internal NetworkVariable<Dictionary<byte, UnmanagedNetworkSerializableType>> ByteUnmanagedNetworkSerializableDictionaryVar;
        internal NetworkVariable<Dictionary<ulong, UnmanagedNetworkSerializableType>> ULongUnmanagedNetworkSerializableDictionaryVar;
        internal NetworkVariable<Dictionary<Vector2, UnmanagedNetworkSerializableType>> Vector2UnmanagedNetworkSerializableDictionaryVar;
        internal NetworkVariable<Dictionary<HashMapKeyClass, UnmanagedNetworkSerializableType>> HashMapKeyClassUnmanagedNetworkSerializableDictionaryVar;

        internal NetworkVariable<NativeArray<UnmanagedNetworkSerializableType>> UnmanagedNetworkSerializableArrayVar;
        internal NetworkVariable<List<UnmanagedNetworkSerializableType>> UnmanagedNetworkSerializableManagedListVar;

        internal NetworkVariable<ManagedNetworkSerializableType> ManagedNetworkSerializableTypeVar;

        internal NetworkVariable<string> StringVar;
        internal NetworkVariable<Guid> GuidVar;
        internal NetworkVariableSubclass<TemplatedValueOnlyReferencedByNetworkVariableSubclass<int>> SubclassVar;
    }

    internal partial class TemplateNetworkBehaviourType<T> : NetworkBehaviour
    {
        public NetworkVariable<T> TheVar = new NetworkVariable<T>();
    }

    internal class IntermediateNetworkBehavior<T> : TemplateNetworkBehaviourType<T>
    {
        public NetworkVariable<T> TheVar2 = new NetworkVariable<T>();
    }
#if !NGO_MINIMALPROJECT
    internal class ClassHavingNetworkBehaviour : IntermediateNetworkBehavior<TestClass>
    {

    }

    // Please do not reference TestClass_ReferencedOnlyByTemplateNetworkBehavourType anywhere other than here!
    internal class ClassHavingNetworkBehaviour2 : TemplateNetworkBehaviourType<TestClass_ReferencedOnlyByTemplateNetworkBehaviourType>
    {

    }

    internal class StructHavingNetworkBehaviour : TemplateNetworkBehaviourType<TestStruct>
    {

    }
#endif

    internal struct StructUsedOnlyInNetworkList : IEquatable<StructUsedOnlyInNetworkList>, INetworkSerializeByMemcpy
    {
        public int Value;

        public bool Equals(StructUsedOnlyInNetworkList other)
        {
            return Value == other.Value;
        }

        public override bool Equals(object obj)
        {
            return obj is StructUsedOnlyInNetworkList other && Equals(other);
        }

        public override int GetHashCode()
        {
            return Value;
        }
    }

}
