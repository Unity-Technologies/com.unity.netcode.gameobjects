using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using UnityEngine;

namespace Unity.Netcode.GameObjects.Editor.Cli
{
    internal static partial class NgoCliQueries
    {
        /// <summary>Most elements shown for a list or other collection value; the count is always the full one.</summary>
        internal const int MaxElementsShown = 32;

        /// <summary>How deep struct and class values are expanded into their fields before falling back to ToString.</summary>
        private const int k_MaxValueDepth = 2;

        private static readonly Dictionary<Type, PropertyInfo> s_ValueProperties = new Dictionary<Type, PropertyInfo>();

        /// <summary>
        /// The NetworkVariable values of each NetworkBehaviour a NetworkObject owns, as this peer sees them. Nested
        /// behaviours carry the path of their GameObject below the NetworkObject. A variable that can't be read
        /// reports why instead of failing the whole object.
        /// </summary>
        internal static List<BehaviourState> DescribeBehaviourState(NetworkManager manager, NetworkObject networkObject, string behaviourFilter)
        {
            var states = new List<BehaviourState>();
            foreach (var behaviour in OwnedBehaviours(networkObject))
            {
                if (!MatchesBehaviour(behaviour, behaviourFilter))
                {
                    continue;
                }
                var state = new BehaviourState
                {
                    Behaviour = behaviour.GetType().Name,
                    Path = RelativePath(networkObject.transform, behaviour.transform),
                };
                foreach (var variable in behaviour.NetworkVariableFields)
                {
                    state.Variables.Add(DescribeVariable(manager, variable));
                }
                states.Add(state);
            }
            if (states.Count == 0)
            {
                RequireBehaviour(networkObject, behaviourFilter);
            }
            return states;
        }

        /// <summary>True when there's no filter, or the behaviour's type name or full name matches it.</summary>
        private static bool MatchesBehaviour(NetworkBehaviour behaviour, string behaviourFilter)
        {
            if (string.IsNullOrEmpty(behaviourFilter))
            {
                return true;
            }
            var type = behaviour.GetType();
            return string.Equals(type.Name, behaviourFilter, StringComparison.OrdinalIgnoreCase)
                || string.Equals(type.FullName, behaviourFilter, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Throws when a behaviour filter matches none of the NetworkObject's behaviours, so a typo isn't silently ignored.</summary>
        internal static void RequireBehaviour(NetworkObject networkObject, string behaviourFilter)
        {
            if (string.IsNullOrEmpty(behaviourFilter))
            {
                return;
            }
            foreach (var behaviour in OwnedBehaviours(networkObject))
            {
                if (MatchesBehaviour(behaviour, behaviourFilter))
                {
                    return;
                }
            }
            throw new ArgumentException($"{networkObject.name} has no NetworkBehaviour named '{behaviourFilter}'. Its behaviours are listed under behaviours in netcode.gameobjects get_object.");
        }

        /// <summary>The NetworkBehaviours NGO assigns to this NetworkObject: a nested NetworkObject owns the ones below it.</summary>
        internal static IEnumerable<NetworkBehaviour> OwnedBehaviours(NetworkObject networkObject)
        {
            foreach (var behaviour in networkObject.GetComponentsInChildren<NetworkBehaviour>(true))
            {
                if (behaviour.GetComponentInParent<NetworkObject>(true) == networkObject)
                {
                    yield return behaviour;
                }
            }
        }

        private static VariableState DescribeVariable(NetworkManager manager, NetworkVariableBase variable)
        {
            var state = new VariableState
            {
                Name = variable.Name,
                Type = FriendlyTypeName(variable.GetType()),
                ReadPerm = variable.ReadPerm,
                WritePerm = variable.WritePerm,
            };
            try
            {
                if (!manager.IsServer && !variable.CanClientRead(manager.LocalClientId))
                {
                    state.Note = $"Not sent to this client: read permission is {variable.ReadPerm}. Read it on the server or the owner.";
                    return state;
                }
                var valueProperty = GetValueProperty(variable.GetType());
                if (valueProperty != null)
                {
                    state.Value = FormatTopLevel(valueProperty.GetValue(variable), state, manager);
                }
                else if (variable is IEnumerable collection)
                {
                    state.Value = FormatTopLevel(collection, state, manager);
                }
                else if (GetEnumeratorMethod(variable.GetType()) is { } getEnumerator)
                {
                    // NetworkList<T> has a public GetEnumerator but doesn't implement IEnumerable.
                    state.Value = FormatTopLevel(new EnumeratorSource((IEnumerator)getEnumerator.Invoke(variable, null)), state, manager);
                }
                else
                {
                    state.Value = variable.ToString();
                }
            }
            catch (Exception exception)
            {
                var inner = exception is TargetInvocationException { InnerException: not null } ? exception.InnerException : exception;
                state.Note = $"Couldn't read the value: {inner.GetType().Name}: {inner.Message}";
            }
            return state;
        }

        /// <summary>The public instance Value property of NetworkVariable&lt;T&gt;, AnticipatedNetworkVariable&lt;T&gt; and similar, cached per type.</summary>
        private static PropertyInfo GetValueProperty(Type variableType)
        {
            if (!s_ValueProperties.TryGetValue(variableType, out var property))
            {
                property = variableType.GetProperty("Value", BindingFlags.Instance | BindingFlags.Public);
                if (property != null && (!property.CanRead || property.GetIndexParameters().Length > 0))
                {
                    property = null;
                }
                s_ValueProperties[variableType] = property;
            }
            return property;
        }

        private static MethodInfo GetEnumeratorMethod(Type variableType)
        {
            var method = variableType.GetMethod("GetEnumerator", BindingFlags.Instance | BindingFlags.Public, null, Type.EmptyTypes, null);
            return method != null && typeof(IEnumerator).IsAssignableFrom(method.ReturnType) ? method : null;
        }

        /// <summary>Lets an enumerator from a duck-typed GetEnumerator be read as a collection.</summary>
        private sealed class EnumeratorSource : IEnumerable
        {
            private readonly IEnumerator m_Enumerator;

            internal EnumeratorSource(IEnumerator enumerator)
            {
                m_Enumerator = enumerator;
            }

            public IEnumerator GetEnumerator() => m_Enumerator;
        }

        /// <summary>A variable's own collection reports its full size in Count and Truncated instead of a marker entry.</summary>
        internal static object FormatTopLevel(object value, VariableState state, NetworkManager manager)
        {
            if (value is IDictionary dictionary)
            {
                var map = FormatDictionary(dictionary, 1, manager, out var total);
                state.Count = total;
                state.Truncated = total > MaxElementsShown;
                return map;
            }
            if (value is IEnumerable collection && !IsScalar(value))
            {
                var items = FormatList(collection, 1, manager, out var total);
                state.Count = total;
                state.Truncated = total > MaxElementsShown;
                return items;
            }
            return FormatValue(value, 0, manager);
        }

        /// <summary>The marker that ends a nested collection cut at <see cref="MaxElementsShown"/>.</summary>
        internal static string MoreMarker(int hidden) => $"(+{hidden} more)";

        /// <summary>
        /// A dictionary whose keys are simple values (numbers, strings, enums) becomes a map keyed by their text.
        /// Other keys, such as references or structs, can share the same text, so that dictionary becomes a list of
        /// {key, value} pairs instead, with each key formatted like a value.
        /// </summary>
        private static object FormatDictionary(IDictionary dictionary, int depth, NetworkManager manager, out int total)
        {
            var shown = new List<DictionaryEntry>();
            var map = new Dictionary<string, object>();
            var keysAreText = true;
            total = 0;
            foreach (DictionaryEntry entry in dictionary)
            {
                if (total < MaxElementsShown)
                {
                    var value = FormatEntryPart(entry.Value, depth, manager);
                    shown.Add(new DictionaryEntry(entry.Key, value));
                    keysAreText = keysAreText && IsTextKey(entry.Key) && map.TryAdd(Convert.ToString(entry.Key, CultureInfo.InvariantCulture), value);
                }
                total++;
            }
            if (keysAreText)
            {
                return map;
            }
            var pairs = new List<object>(shown.Count);
            foreach (var entry in shown)
            {
                pairs.Add(new Dictionary<string, object> { ["key"] = FormatEntryPart(entry.Key, depth, manager), ["value"] = entry.Value });
            }
            return pairs;
        }

        private static object FormatEntryPart(object value, int depth, NetworkManager manager)
        {
            return depth <= k_MaxValueDepth ? FormatValue(value, depth, manager) : value?.ToString();
        }

        private static bool IsTextKey(object key)
        {
            return key is Enum || key is decimal || key.GetType().IsPrimitive || IsScalar(key);
        }

        private static List<object> FormatList(IEnumerable collection, int depth, NetworkManager manager, out int total)
        {
            var result = new List<object>();
            total = 0;
            foreach (var item in collection)
            {
                if (total < MaxElementsShown)
                {
                    result.Add(depth <= k_MaxValueDepth ? FormatValue(item, depth, manager) : item?.ToString());
                }
                total++;
            }
            return result;
        }

        /// <summary>
        /// Turns a NetworkVariable value into plain data the CLI can return: numbers, strings and enum names as they
        /// are, Unity vectors, quaternions and colours as arrays, references as their ids and names, collections as
        /// capped lists and maps, and other structs and classes as their public and serialized fields, a couple of
        /// levels deep. References resolve on <paramref name="manager"/>, the peer being read; null means
        /// NetworkManager.Singleton.
        /// </summary>
        internal static object FormatValue(object value, int depth, NetworkManager manager = null)
        {
            switch (value)
            {
                case null:
                    return null;
                case string or bool or char:
                    return value;
                case Enum e:
                    return e.ToString();
                case float f:
                    return f;
                case double d:
                    return d;
                case Vector2 v:
                    return new[] { v.x, v.y };
                case Vector3 v:
                    return new[] { v.x, v.y, v.z };
                case Vector4 v:
                    return new[] { v.x, v.y, v.z, v.w };
                case Vector2Int v:
                    return new[] { v.x, v.y };
                case Vector3Int v:
                    return new[] { v.x, v.y, v.z };
                case Quaternion q:
                    return new[] { q.x, q.y, q.z, q.w };
                case Color c:
                    return new[] { c.r, c.g, c.b, c.a };
                case Color32 c:
                    return new[] { (int)c.r, c.g, c.b, c.a };
                case NetworkObjectReference reference:
                    return DescribeReference(reference, manager);
                case NetworkBehaviourReference reference:
                    return DescribeReference(reference, manager);
                case UnityEngine.Object unityObject:
                    // A destroyed object compares equal to null.
                    return unityObject ? unityObject.name : null;
            }

            var type = value.GetType();
            if (type.IsPrimitive || value is decimal)
            {
                return value;
            }
            if (IsScalar(value))
            {
                return value.ToString();
            }
            // Nested collections have no Count of their own, so a cut one ends with a marker saying how much is hidden.
            if (value is IDictionary dictionary)
            {
                var formatted = FormatDictionary(dictionary, depth + 1, manager, out var total);
                if (total > MaxElementsShown)
                {
                    if (formatted is Dictionary<string, object> map)
                    {
                        map[MoreMarker(total - MaxElementsShown)] = null;
                    }
                    else
                    {
                        ((List<object>)formatted).Add(MoreMarker(total - MaxElementsShown));
                    }
                }
                return formatted;
            }
            if (value is IEnumerable enumerable)
            {
                var items = FormatList(enumerable, depth + 1, manager, out var total);
                if (total > MaxElementsShown)
                {
                    items.Add(MoreMarker(total - MaxElementsShown));
                }
                return items;
            }
            if (depth >= k_MaxValueDepth)
            {
                return value.ToString();
            }
            var fields = GetDataFields(type);
            if (fields.Count == 0)
            {
                return value.ToString();
            }
            var members = new Dictionary<string, object>();
            foreach (var (name, field) in fields)
            {
                members[name] = FormatValue(field.GetValue(value), depth + 1, manager);
            }
            return members;
        }

        private static readonly Dictionary<Type, List<(string Name, FieldInfo Field)>> s_DataFields = new Dictionary<Type, List<(string, FieldInfo)>>();

        /// <summary>
        /// The fields that hold a struct or class's data, as Unity serializes it: public fields, and non-public ones
        /// marked [SerializeField] (an auto-property's [field: SerializeField] backing field goes by the property name).
        /// </summary>
        private static List<(string Name, FieldInfo Field)> GetDataFields(Type type)
        {
            if (!s_DataFields.TryGetValue(type, out var fields))
            {
                fields = new List<(string, FieldInfo)>();
                foreach (var field in type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
                {
                    if (field.IsPublic || field.IsDefined(typeof(SerializeField), false))
                    {
                        var name = field.Name;
                        if (name.StartsWith("<", StringComparison.Ordinal) && name.EndsWith(">k__BackingField", StringComparison.Ordinal))
                        {
                            name = name.Substring(1, name.Length - "<>k__BackingField".Length);
                        }
                        fields.Add((name, field));
                    }
                }
                s_DataFields[type] = fields;
            }
            return fields;
        }

        /// <summary>
        /// A default reference (id 0, never assigned to a spawned object) or one made from null (id ulong.MaxValue)
        /// points at nothing.
        /// </summary>
        private static bool IsEmpty(NetworkObjectReference reference) => reference.NetworkObjectId is 0 or ulong.MaxValue;

        /// <summary>An empty reference is null; one this peer can't resolve keeps its ids and has no name.</summary>
        private static Dictionary<string, object> DescribeReference(NetworkObjectReference reference, NetworkManager manager)
        {
            if (IsEmpty(reference))
            {
                return null;
            }
            var result = new Dictionary<string, object> { ["networkObjectId"] = (long)reference.NetworkObjectId };
            if (reference.TryGet(out var referenced, manager))
            {
                result["name"] = referenced.name;
            }
            return result;
        }

        private static Dictionary<string, object> DescribeReference(NetworkBehaviourReference reference, NetworkManager manager)
        {
            if (IsEmpty(reference.ObjectReference))
            {
                return null;
            }
            var result = new Dictionary<string, object>
            {
                ["networkObjectId"] = (long)reference.ObjectReference.NetworkObjectId,
                ["behaviourId"] = (int)reference.NetworkBehaviourId,
            };
            if (reference.TryGet(out NetworkBehaviour referenced, manager))
            {
                result["behaviour"] = referenced.GetType().Name;
                result["name"] = referenced.name;
            }
            return result;
        }

        /// <summary>Values best shown as their text: Unity.Collections fixed strings, and Guid-like types with no fields.</summary>
        private static bool IsScalar(object value)
        {
            if (value is string)
            {
                return true;
            }
            var type = value.GetType();
            return (type.Namespace == "Unity.Collections" && type.Name.StartsWith("FixedString", StringComparison.Ordinal))
                || value is Guid || value is DateTime || value is TimeSpan;
        }

        /// <summary>NetworkVariable&lt;Int32&gt; rather than NetworkVariable`1.</summary>
        private static string FriendlyTypeName(Type type)
        {
            if (!type.IsGenericType)
            {
                return type.Name;
            }
            var name = type.Name;
            var tick = name.IndexOf('`');
            if (tick >= 0)
            {
                name = name.Substring(0, tick);
            }
            var arguments = type.GetGenericArguments();
            var names = new string[arguments.Length];
            for (var i = 0; i < arguments.Length; i++)
            {
                names[i] = FriendlyTypeName(arguments[i]);
            }
            return $"{name}<{string.Join(", ", names)}>";
        }

        /// <summary>The path of <paramref name="child"/> below <paramref name="root"/>, or null when they're the same.</summary>
        private static string RelativePath(Transform root, Transform child)
        {
            if (child == root)
            {
                return null;
            }
            var parts = new List<string>();
            for (var current = child; current != null && current != root; current = current.parent)
            {
                parts.Add(current.name);
            }
            parts.Reverse();
            return string.Join("/", parts);
        }
    }
}
