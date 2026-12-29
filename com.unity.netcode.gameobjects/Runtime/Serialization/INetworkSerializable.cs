namespace Unity.Netcode
{
    /// <summary>
    /// Interface for implementing custom serializable types.
    /// </summary>
    /// <remarks>
    /// Collections of <see cref="INetworkSerializable"/> are not bounds-checked against the received buffer below a fixed trusted length.
    /// Avoid types that contain collections of themselves. Each nesting level multiplies the number of elements a malicious message can make the receiver allocate.
    /// </remarks>
    public interface INetworkSerializable
    {
        /// <summary>
        /// Provides bi-directional serialization to read and write the desired data to serialize this type.
        /// </summary>
        /// <param name="serializer">The serializer to use to read and write the data.</param>
        /// <typeparam name="T">
        /// Either BufferSerializerReader or BufferSerializerWriter, depending whether the serializer
        /// is in read mode or write mode.
        /// </typeparam>
        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter;
    }
}
