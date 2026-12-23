# Unity primitives

Unity Primitive `Color`, `Color32`, `Vector2`, `Vector3`, `Vector2Int`, `Vector3Int`, `Vector4`, `Quaternion`, `Pose`, `Ray`, `Ray2D`, `EntityId` and `Hash128` types will be serialized by built-in serialization code.

An `EntityId` is only valid in the process that created it. Another client or server can't use it to find the same object.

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
