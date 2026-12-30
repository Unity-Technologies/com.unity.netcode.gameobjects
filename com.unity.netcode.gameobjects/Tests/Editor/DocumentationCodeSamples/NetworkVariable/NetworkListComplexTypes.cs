using Unity.Netcode;
using UnityEngine;

namespace DocumentationCodeSamples
{
    #region PlayerStateWithBoosters
    /// <summary>Tracks weapon boosters for a player.</summary>
    public class PlayerState : NetworkBehaviour
    {
        // ^^^^^^^ including all code from previous example ^^^^^^^

        // The weapon booster currently applied to a player
        private NetworkVariable<WeaponBooster> PlayerWeaponBooster = new NetworkVariable<WeaponBooster>();

        /// <summary>
        /// A list of team members active "area weapon boosters" that can be applied if the local player
        /// is within their range.
        /// </summary>
        private NetworkList<AreaWeaponBooster> TeamAreaWeaponBoosters = new NetworkList<AreaWeaponBooster>();

        void Start()
        {
            /*At this point, the object hasn't been network spawned yet, so you're not allowed to edit network variables! */
            //list.Add(new AreaWeaponBooster());
        }

        void Update()
        {
            //This is just an example that shows how to add an element to the list after its initialization:
            if (!IsServer) { return; } //remember: only the server can edit the list
            if (Input.GetKeyUp(KeyCode.UpArrow))
            {
                TeamAreaWeaponBoosters.Add(new AreaWeaponBooster());
            }
        }

        /// <summary>Subscribes to list change events.</summary>
        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();
            if (IsClient)
            {
                TeamAreaWeaponBoosters.OnListChanged += OnClientListChanged;
            }
            if (IsServer)
            {
                TeamAreaWeaponBoosters.OnListChanged += OnServerListChanged;
                TeamAreaWeaponBoosters.Add(new AreaWeaponBooster()); //if you want to initialize the list with some default values, this is a good time to do so.
            }
        }

        void OnServerListChanged(NetworkListEvent<AreaWeaponBooster> changeEvent)
        {
            Debug.Log($"[S] The list changed and now has {TeamAreaWeaponBoosters.Count} elements");
        }

        void OnClientListChanged(NetworkListEvent<AreaWeaponBooster> changeEvent)
        {
            Debug.Log($"[C] The list changed and now has {TeamAreaWeaponBoosters.Count} elements");
        }
    }

    /// <summary>
    /// Example: Complex Type
    /// This is an example of how one might handle tracking any weapon booster currently applied
    /// to a player.
    /// </summary>
    public struct WeaponBooster : INetworkSerializable, System.IEquatable<WeaponBooster>
    {
        /// <summary>Multiplier applied to weapon power.</summary>
        public float PowerAmplifier;
        /// <summary>How long the booster lasts, in seconds.</summary>
        public float Duration;

        /// <summary>Reads or writes the booster fields.</summary>
        /// <param name="serializer">The serializer used to read or write.</param>
        /// <typeparam name="T">The reader or writer type.</typeparam>
        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
        {
            if (serializer.IsReader)
            {
                var reader = serializer.GetFastBufferReader();
                reader.ReadValueSafe(out PowerAmplifier);
                reader.ReadValueSafe(out Duration);
            }
            else
            {
                var writer = serializer.GetFastBufferWriter();
                writer.WriteValueSafe(PowerAmplifier);
                writer.WriteValueSafe(Duration);
            }
        }

        /// <summary>Returns true if both boosters have the same values.</summary>
        /// <param name="other">The booster to compare with.</param>
        /// <returns>True if the boosters are equal.</returns>
        public bool Equals(WeaponBooster other)
        {
            return PowerAmplifier == other.PowerAmplifier && Duration == other.Duration;
        }
    }
    #endregion

    #region AreaWeaponBooster
    /// <summary>
    /// Example: Nesting Complex Types
    /// This example uses the previous WeaponBooster complex type to be a "container" for
    /// the "weapon booster" information of an AreaWeaponBooster.  It then provides additional
    /// information that would allow clients to easily determine, based on location and radius,
    /// if it should add (for example) a special power up HUD symbol or special-FX to the local
    /// player.
    /// </summary>
    public struct AreaWeaponBooster : INetworkSerializable, System.IEquatable<AreaWeaponBooster>
    {
        /// <summary>The booster applied inside the area.</summary>
        public WeaponBooster ApplyWeaponBooster; // the nested complex type
        /// <summary>Radius of the area of effect.</summary>
        public float Radius;
        /// <summary>World position of the area's center.</summary>
        public Vector3 Location;
        /// <summary>Reads or writes the area booster fields.</summary>
        /// <param name="serializer">The serializer used to read or write.</param>
        /// <typeparam name="T">The reader or writer type.</typeparam>
        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
        {
            if (serializer.IsReader)
            {
                // The complex type handles its own de-serialization
                serializer.SerializeValue(ref ApplyWeaponBooster);
                // Now de-serialize the non-complex type properties
                var reader = serializer.GetFastBufferReader();
                reader.ReadValueSafe(out Radius);
                reader.ReadValueSafe(out Location);
            }
            else
            {
                // The complex type handles its own serialization
                serializer.SerializeValue(ref ApplyWeaponBooster);
                // Now serialize the non-complex type properties
                var writer = serializer.GetFastBufferWriter();
                writer.WriteValueSafe(Radius);
                writer.WriteValueSafe(Location);
            }
        }

        /// <summary>Returns true if both area boosters have the same values.</summary>
        /// <param name="other">The area booster to compare with.</param>
        /// <returns>True if the area boosters are equal.</returns>
        public bool Equals(AreaWeaponBooster other)
        {
            return ApplyWeaponBooster.Equals(other.ApplyWeaponBooster) && Radius == other.Radius && Location == other.Location;
        }
    }
    #endregion
}
