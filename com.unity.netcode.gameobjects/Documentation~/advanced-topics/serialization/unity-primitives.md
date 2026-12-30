# Unity primitives

Unity Primitive `Color`, `Color32`, `Vector2`, `Vector3`, `Vector4`, `Quaternion`, `Pose`, `Ray`, `Ray2D`, `EntityId` and `Hash128` types will be serialized by built-in serialization code.

An `EntityId` is only valid in the process that created it, so another client or server can't use it to find the same object.

To refer to an object across the network, send a [`NetworkObjectReference`](networkobject-serialization.md) instead. The receiver can resolve it to the matching `NetworkObject`.

```csharp
[Rpc(SendTo.ClientsAndHost)]
void BarClientRpc(Color somecolor) { /* ... */ }

void Update()
{
    if (Input.GetKeyDown(KeyCode.P))
    {
        BarClientRpc(Color.red); // Server -> Client
    }
}
```
