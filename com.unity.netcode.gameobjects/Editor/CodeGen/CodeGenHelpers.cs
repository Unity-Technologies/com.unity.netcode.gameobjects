using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Mono.Cecil.Rocks;
using Unity.Collections;
using Unity.CompilationPipeline.Common.Diagnostics;
using Unity.CompilationPipeline.Common.ILPostProcessing;
using UnityEngine;
using Object = System.Object;

namespace Unity.Netcode.GameObjects.Editor.CodeGen
{
    internal static class CodeGenHelpers
    {
        public const string DotnetModuleName = "netstandard.dll";
        public const string UnityModuleName = "UnityEngine.CoreModule.dll";
        public const string NetcodeModuleName = "Unity.Netcode.Runtime.dll";

        public const string RuntimeAssemblyName = "Unity.Netcode.Runtime";
        public const string ComponentsAssemblyName = "Unity.Netcode.Components";

        public static readonly string NetworkBehaviour_FullName = typeof(NetworkBehaviour).FullName;
        public static readonly string INetworkMessage_FullName = typeof(INetworkMessage).FullName;
        public static readonly string ServerRpcAttribute_FullName = typeof(ServerRpcAttribute).FullName;
        public static readonly string ClientRpcAttribute_FullName = typeof(ClientRpcAttribute).FullName;
        public static readonly string RpcAttribute_FullName = typeof(RpcAttribute).FullName;
        public static readonly string ServerRpcParams_FullName = typeof(ServerRpcParams).FullName;
        public static readonly string ClientRpcParams_FullName = typeof(ClientRpcParams).FullName;
        public static readonly string RpcParams_FullName = typeof(RpcParams).FullName;
        public static readonly string ClientRpcSendParams_FullName = typeof(ClientRpcSendParams).FullName;
        public static readonly string ClientRpcReceiveParams_FullName = typeof(ClientRpcReceiveParams).FullName;
        public static readonly string ServerRpcSendParams_FullName = typeof(ServerRpcSendParams).FullName;
        public static readonly string ServerRpcReceiveParams_FullName = typeof(ServerRpcReceiveParams).FullName;
        public static readonly string INetworkSerializable_FullName = typeof(INetworkSerializable).FullName;
        public static readonly string INetworkSerializeByMemcpy_FullName = typeof(INetworkSerializeByMemcpy).FullName;
        public static readonly string IUTF8Bytes_FullName = typeof(IUTF8Bytes).FullName;
        public static readonly string UnityColor_FullName = typeof(Color).FullName;
        public static readonly string UnityColor32_FullName = typeof(Color32).FullName;
        public static readonly string UnityVector2_FullName = typeof(Vector2).FullName;
        public static readonly string UnityVector3_FullName = typeof(Vector3).FullName;
        public static readonly string UnityVector4_FullName = typeof(Vector4).FullName;
        public static readonly string UnityQuaternion_FullName = typeof(Quaternion).FullName;
        public static readonly string UnityPose_FullName = typeof(Pose).FullName;
        public static readonly string UnityRay_FullName = typeof(Ray).FullName;
        public static readonly string UnityRay2D_FullName = typeof(Ray2D).FullName;
        public static readonly string UnityEntityId_FullName = typeof(EntityId).FullName;
        public static readonly string UnityHash128_FullName = typeof(Hash128).FullName;

        public static uint Hash(this MethodDefinition methodDefinition)
        {
            var sigArr = Encoding.UTF8.GetBytes($"{methodDefinition.Module.Name} / {methodDefinition.FullName}");
            var sigLen = sigArr.Length;
            unsafe
            {
                fixed (byte* sigPtr = sigArr)
                {
                    return XXHash.Hash32(sigPtr, sigLen);
                }
            }
        }

        public static bool IsSubclassOf(this TypeDefinition typeDefinition, string classTypeFullName)
        {
            if (typeDefinition == null || !typeDefinition.IsClass)
            {
                return false;
            }

            var baseTypeRef = typeDefinition.BaseType;
            while (baseTypeRef != null)
            {
                if (baseTypeRef.FullName == classTypeFullName)
                {
                    return true;
                }

                try
                {
                    var resolved = baseTypeRef.Resolve();
                    if (resolved == null)
                    {
                        return false;
                    }

                    baseTypeRef = resolved.BaseType;
                }
                catch
                {
                    return false;
                }
            }

            return false;
        }

        public static string FullNameWithGenericParameters(this TypeReference typeReference, GenericParameter[] contextGenericParameters, TypeReference[] contextGenericParameterTypes)
        {
            var name = typeReference.FullName;
            if (typeReference.HasGenericParameters)
            {
                name += "<";
                for (var i = 0; i < typeReference.Resolve().GenericParameters.Count; ++i)
                {
                    if (i != 0)
                    {
                        name += ", ";
                    }

                    for (var j = 0; j < contextGenericParameters.Length; ++j)
                    {
                        if (typeReference.GenericParameters[i].FullName == contextGenericParameters[i].FullName)
                        {
                            name += contextGenericParameterTypes[i].FullName;
                            break;
                        }
                    }
                }

                name += ">";
            }

            return name;
        }
        public static TypeReference MakeGenericType(this TypeReference self, params TypeReference[] arguments)
        {
            if (self.GenericParameters.Count != arguments.Length)
            {
                throw new ArgumentException();
            }

            var instance = new GenericInstanceType(self);
            foreach (var argument in arguments)
            {
                instance.GenericArguments.Add(argument);
            }

            return instance;
        }

        public static MethodReference MakeGeneric(this MethodReference self, params TypeReference[] arguments)
        {
            var reference = new MethodReference(self.Name, self.ReturnType)
            {
                DeclaringType = self.DeclaringType.MakeGenericType(arguments),
                HasThis = self.HasThis,
                ExplicitThis = self.ExplicitThis,
                CallingConvention = self.CallingConvention,
            };

            foreach (var parameter in self.Parameters)
            {
                reference.Parameters.Add(new ParameterDefinition(parameter.ParameterType));
            }

            foreach (var generic_parameter in self.GenericParameters)
            {
                reference.GenericParameters.Add(new GenericParameter(generic_parameter.Name, reference));
            }

            return reference;
        }

        public static bool IsSubclassOf(this TypeReference typeReference, TypeReference baseClass)
        {
            if (typeReference == null)
            {
                return false;
            }
            var type = typeReference.Resolve();
            if (type?.BaseType == null || type.BaseType.Name == nameof(Object))
            {
                return false;
            }

            if (type.BaseType.Resolve() == baseClass.Resolve())
            {
                return true;
            }

            return type.BaseType.IsSubclassOf(baseClass);
        }

        public static bool HasInterface(this TypeReference typeReference, string interfaceTypeFullName)
        {
            if (typeReference == null || typeReference.IsArray)
            {
                return false;
            }

            try
            {
                var typeDef = typeReference.Resolve();
                if (typeDef == null || typeDef.IsInterface)
                {
                    return false;
                }

                // Note: this won't catch generics correctly.
                //
                //     class Foo<T>: IInterface<T> {}
                //     class Bar: Foo<int> {}
                //
                // Bar.HasInterface(IInterface<int>) -> returns false even though it should be true.
                //
                // This can be fixed (see GetAllFieldsAndResolveGenerics() in NetworkBehaviourILPP to understand how)
                // but right now we don't need that to work so it's left alone to reduce complexity
                if (typeDef.BaseType.HasInterface(interfaceTypeFullName))
                {
                    return true;
                }
                var typeFaces = typeDef.Interfaces;
                return typeFaces.Any(iface => iface.InterfaceType.FullName == interfaceTypeFullName);
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// Collects every type that assembly scoped code cannot access when it uses <paramref name="type"/>.
        /// This is each private or protected nested type in its nesting chain, or in the chain of its generic arguments.
        /// A protected internal type is only hidden when it is declared in an assembly whose internals <paramref name="consumer"/> cannot see.
        /// </summary>
        /// <param name="type">The type the generated code uses.</param>
        /// <param name="consumer">The assembly the generated code is emitted into.</param>
        /// <param name="hidden">Receives each inaccessible type, without duplicates.</param>
        public static void CollectTypesHiddenFromAssembly(this TypeReference type, AssemblyDefinition consumer, List<TypeDefinition> hidden)
        {
            if (type is GenericInstanceType genericInstance)
            {
                foreach (var argument in genericInstance.GenericArguments)
                {
                    argument.CollectTypesHiddenFromAssembly(consumer, hidden);
                }
            }
            else if (type is TypeSpecification specification)
            {
                specification.ElementType.CollectTypesHiddenFromAssembly(consumer, hidden);
                return;
            }

            for (var definition = type.Resolve(); definition != null && definition.IsNested; definition = definition.DeclaringType)
            {
                var isHidden = definition.IsNestedPrivate || definition.IsNestedFamily || definition.IsNestedFamilyAndAssembly ||
                    (definition.IsNestedFamilyOrAssembly && !consumer.CanSeeInternalsOf(definition.Module.Assembly));
                if (isHidden && !hidden.Contains(definition))
                {
                    hidden.Add(definition);
                }
            }
        }

        /// <summary>
        /// Checks whether code in <paramref name="consumer"/> can access the internal members of <paramref name="owner"/>.
        /// </summary>
        /// <param name="consumer">The assembly that accesses the members.</param>
        /// <param name="owner">The assembly that declares the members.</param>
        /// <returns>True if both are the same assembly, or <paramref name="owner"/> grants <paramref name="consumer"/> InternalsVisibleTo.</returns>
        private static bool CanSeeInternalsOf(this AssemblyDefinition consumer, AssemblyDefinition owner)
        {
            if (owner.Name.Name == consumer.Name.Name)
            {
                return true;
            }

            // InternalsVisibleTo takes "Name" or "Name, PublicKey=..."; only the simple name matters here.
            return owner.CustomAttributes.Any(attribute =>
                attribute.AttributeType.FullName == typeof(System.Runtime.CompilerServices.InternalsVisibleToAttribute).FullName &&
                attribute.ConstructorArguments.Count == 1 &&
                attribute.ConstructorArguments[0].Value is string friend &&
                friend.Split(',')[0].Trim() == consumer.Name.Name);
        }

        /// <summary>
        /// Checks a generic method instantiation against the generic constraints of the method it instantiates.
        /// Mono does not enforce these on the calls codegen emits, but CoreCLR does, and it rejects the entire
        /// calling method if any single call in it violates them.
        /// </summary>
        /// <param name="method">The instantiation to validate.</param>
        /// <param name="violation">Why the instantiation is invalid, or null when it is valid.</param>
        /// <returns>True if every generic argument satisfies its parameter's constraints.</returns>
        public static bool SatisfiesGenericConstraints(this GenericInstanceMethod method, out string violation)
        {
            var genericParameters = method.ElementMethod.Resolve().GenericParameters;
            for (var i = 0; i < genericParameters.Count; ++i)
            {
                var parameter = genericParameters[i];
                var argument = method.GenericArguments[i];
                violation = GetConstraintViolation(parameter, argument, method.GenericArguments);
                if (violation != null)
                {
                    violation = $"{argument.FullName} {violation} (required by {parameter.Name} on {method.ElementMethod.Name})";
                    return false;
                }
            }

            violation = null;
            return true;
        }

        private static string GetConstraintViolation(GenericParameter parameter, TypeReference argument, IList<TypeReference> methodArguments)
        {
            var resolved = argument.Resolve();
            if (resolved == null)
            {
                return "could not be resolved";
            }

            if (parameter.HasNotNullableValueTypeConstraint && (!resolved.IsValueType || resolved.FullName == typeof(Nullable<>).FullName))
            {
                return "is not a non-nullable value type";
            }

            if (parameter.HasReferenceTypeConstraint && resolved.IsValueType)
            {
                return "is not a reference type";
            }

            if (parameter.HasDefaultConstructorConstraint && !resolved.IsValueType && (resolved.IsAbstract || !HasPublicParameterlessConstructor(resolved)))
            {
                return "does not have a public parameterless constructor";
            }

            foreach (var constraint in parameter.Constraints)
            {
#if CECIL_CONSTRAINTS_ARE_TYPE_REFERENCES
                var constraintType = constraint;
#else
                var constraintType = constraint.ConstraintType;
#endif
                // The unmanaged constraint is encoded as System.ValueType modreq(UnmanagedType); the runtime only checks the value type part.
                if (constraintType is RequiredModifierType modifierType)
                {
                    constraintType = modifierType.ElementType;
                }

                constraintType = SubstituteGenericArguments(constraintType, GenericParameterType.Method, methodArguments);
                if (constraintType.FullName == typeof(ValueType).FullName)
                {
                    continue;
                }

                if (!IsAssignableTo(argument, constraintType.FullName))
                {
                    return $"does not implement or derive from {constraintType.FullName}";
                }
            }

            return null;
        }

        private static bool HasPublicParameterlessConstructor(TypeDefinition type)
        {
            foreach (var method in type.Methods)
            {
                if (method.IsConstructor && !method.IsStatic && method.IsPublic && !method.HasParameters)
                {
                    return true;
                }
            }

            return false;
        }

        private static bool IsAssignableTo(TypeReference type, string targetFullName)
        {
            if (type.FullName == targetFullName)
            {
                return true;
            }

            var resolved = type.Resolve();
            if (resolved == null)
            {
                return false;
            }

            // Interfaces and the base type are declared against the definition's own generic parameters, so close them over this instance's arguments.
            var typeArguments = (type as GenericInstanceType)?.GenericArguments;
            foreach (var implemented in resolved.Interfaces)
            {
                if (IsAssignableTo(SubstituteGenericArguments(implemented.InterfaceType, GenericParameterType.Type, typeArguments), targetFullName))
                {
                    return true;
                }
            }

            return resolved.BaseType != null && IsAssignableTo(SubstituteGenericArguments(resolved.BaseType, GenericParameterType.Type, typeArguments), targetFullName);
        }

        private static TypeReference SubstituteGenericArguments(TypeReference type, GenericParameterType parameterType, IList<TypeReference> arguments)
        {
            if (arguments == null)
            {
                return type;
            }

            if (type is GenericParameter genericParameter && genericParameter.Type == parameterType)
            {
                return arguments[genericParameter.Position];
            }

            if (type is GenericInstanceType genericInstance)
            {
                var substituted = new GenericInstanceType(genericInstance.ElementType);
                foreach (var argument in genericInstance.GenericArguments)
                {
                    substituted.GenericArguments.Add(SubstituteGenericArguments(argument, parameterType, arguments));
                }
                return substituted;
            }

            return type;
        }

        public static bool IsSerializable(this TypeReference typeReference)
        {
            var typeSystem = typeReference.Module.TypeSystem;

            // C# primitives
            if (typeReference == typeSystem.Boolean)
            {
                return true;
            }

            if (typeReference == typeSystem.Char)
            {
                return true;
            }

            if (typeReference == typeSystem.SByte)
            {
                return true;
            }

            if (typeReference == typeSystem.Byte)
            {
                return true;
            }

            if (typeReference == typeSystem.Int16)
            {
                return true;
            }

            if (typeReference == typeSystem.UInt16)
            {
                return true;
            }

            if (typeReference == typeSystem.Int32)
            {
                return true;
            }

            if (typeReference == typeSystem.UInt32)
            {
                return true;
            }

            if (typeReference == typeSystem.Int64)
            {
                return true;
            }

            if (typeReference == typeSystem.UInt64)
            {
                return true;
            }

            if (typeReference == typeSystem.Single)
            {
                return true;
            }

            if (typeReference == typeSystem.Double)
            {
                return true;
            }

            if (typeReference == typeSystem.String)
            {
                return true;
            }

            // Unity primitives
            if (typeReference.FullName == UnityColor_FullName)
            {
                return true;
            }

            if (typeReference.FullName == UnityColor32_FullName)
            {
                return true;
            }

            if (typeReference.FullName == UnityVector2_FullName)
            {
                return true;
            }

            if (typeReference.FullName == UnityVector3_FullName)
            {
                return true;
            }

            if (typeReference.FullName == UnityVector4_FullName)
            {
                return true;
            }

            if (typeReference.FullName == UnityQuaternion_FullName)
            {
                return true;
            }

            if (typeReference.FullName == UnityPose_FullName)
            {
                return true;
            }

            if (typeReference.FullName == UnityRay_FullName)
            {
                return true;
            }

            if (typeReference.FullName == UnityRay2D_FullName)
            {
                return true;
            }

            if (typeReference.FullName == UnityEntityId_FullName)
            {
                return true;
            }

            if (typeReference.FullName == UnityHash128_FullName)
            {
                return true;
            }

            // Enum
            if (typeReference.GetEnumAsInt() != null)
            {
                return true;
            }

            // INetworkSerializable
            if (typeReference.HasInterface(INetworkSerializable_FullName))
            {
                return true;
            }

            // Static array
            if (typeReference.IsArray)
            {
                return typeReference.GetElementType().IsSerializable();
            }

            return false;
        }

        public static TypeReference GetEnumAsInt(this TypeReference typeReference)
        {
            if (typeReference.IsArray)
            {
                return null;
            }

            try
            {
                var typeDef = typeReference.Resolve();
                return typeDef.IsEnum ? typeDef.GetEnumUnderlyingType() : null;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// Finds the starting index of a method signature declaration
        /// </summary>
        /// <param name="line">The line of text to scan</param>
        /// <param name="name">The name of the method to search for</param>
        /// <returns>The starting index of the signature declaration if a declaration was found; otherwise -1</returns>
        private static int IndexOfSignature(string line, string name)
        {
            var column = line.IndexOf(name, StringComparison.Ordinal);
            while (column >= 0)
            {
                // Skip any whitespace between the name and what follows it
                var end = column + name.Length;
                while (end < line.Length && char.IsWhiteSpace(line[end]))
                {
                    end++;
                }
                if (end < line.Length && (line[end] == '(' || line[end] == '<'))
                {
                    return column;
                }

                // Check if there's a next match
                column = line.IndexOf(name, column + 1, StringComparison.Ordinal);
            }
            return -1;
        }

        /// <summary>
        /// Finds the line of <paramref name="method"/>'s signature declaration.
        /// </summary>
        /// <returns>The sequence point, or null if the method has no debug information.</returns>
        public static SequencePoint GetSignatureLocation(this MethodDefinition method)
        {
            // The SourceLocation is the first line of the method body.
            var bodyPoint = method.GetSourceLocation();
            if (bodyPoint == null)
            {
                return method.DeclaringType.GetSourceLocation();
            }

            try
            {
                var lines = File.ReadAllLines(bodyPoint.Document.Url);
                var startIndex = Math.Min(bodyPoint.StartLine, lines.Length) - 1;
                // Work backwards from the first line in the method body
                for (var i = startIndex; i >= 0; i--)
                {
                    // If this line includes the method definition: FooBar(
                    var column = IndexOfSignature(lines[i], method.Name);
                    if (column < 0)
                    {
                        // A line above the body that ends a statement or block belongs to the previous member.
                        if (i < startIndex && (lines[i].Contains(';') || lines[i].Contains('}')))
                        {
                            break;
                        }
                        continue;
                    }

                    return new SequencePoint(method.Body.Instructions[0], bodyPoint.Document)
                    {
                        StartLine = i + 1,
                        EndLine = i + 1,
                        StartColumn = column + 1,
                        EndColumn = column + 1 + method.Name.Length,
                    };
                }
            }
            catch (Exception)
            {
                // We don't need to do anything on failure
            }
            // If we didn't find anything else, just use the first line of the method body that we found earlier
            return bodyPoint;
        }

        /// <summary>
        /// Finds the first visible line of <paramref name="method"/> in the user's source, so a diagnostic or log can point at it.
        /// </summary>
        /// <returns>The sequence point, or null if the method has no debug information.</returns>
        public static SequencePoint GetSourceLocation(this MethodDefinition method)
        {
            foreach (var sequencePoint in method.DebugInformation.SequencePoints)
            {
                if (sequencePoint.IsHidden)
                {
                    continue;
                }
                return sequencePoint;
            }
            return null;
        }

        /// <summary>
        /// Finds the first visible line of any method in <paramref name="type"/>, so a diagnostic or log can at least open the right file.
        /// </summary>
        /// <returns>The sequence point, or null if the type has no debug information.</returns>
        public static SequencePoint GetSourceLocation(this TypeDefinition type)
        {
            foreach (var method in type.Methods)
            {
                if (!method.HasBody)
                {
                    continue;
                }

                var sequencePoint = method.GetSourceLocation();
                if (sequencePoint != null)
                {
                    return sequencePoint;
                }
            }

            return null;
        }

        /// <summary>
        /// Finds where <paramref name="field"/> is declared in the user's source. Fields carry no debug information of their own,
        /// but a field initializer is compiled into the constructor with a sequence point on the declaration, so this looks for
        /// the store to the field there. Falls back to <see cref="GetSourceLocation(TypeDefinition)"/> when the field has no initializer.
        /// </summary>
        /// <returns>The sequence point, or null if the declaring type has no debug information.</returns>
        public static SequencePoint GetSourceLocation(this FieldDefinition field)
        {
            var storeOpCode = field.IsStatic ? OpCodes.Stsfld : OpCodes.Stfld;
            foreach (var method in field.DeclaringType.Methods)
            {
                if (!method.IsConstructor || method.IsStatic != field.IsStatic || !method.HasBody)
                {
                    continue;
                }
                SequencePoint lastVisible = null;
                foreach (var instruction in method.Body.Instructions)
                {
                    // Store the last visible line as the line we're looking for might not be visible
                    // Once we find the line we're looking for we want to return the last visible line
                    var sequencePoint = method.DebugInformation.GetSequencePoint(instruction);
                    if (sequencePoint != null && !sequencePoint.IsHidden)
                    {
                        lastVisible = sequencePoint;
                    }

                    // We're only looking for the store op codes on fields
                    var fieldReference = instruction.Operand as FieldReference;
                    if (instruction.OpCode != storeOpCode || fieldReference == null)
                    {
                        continue;
                    }

                    // If this is the field we're looking for and we have a visible instruction, then we've found what we're looking for!
                    if (fieldReference.Resolve() == field && lastVisible != null)
                    {
                        return lastVisible;
                    }
                }
            }

            return field.DeclaringType.GetSourceLocation();
        }

        /// <summary>
        /// Finds where <paramref name="member"/> is in the user's source. Called only when a diagnostic or log needs a location,
        /// because finding a field's line scans its constructor's IL.
        /// </summary>
        /// <returns>The sequence point, or null if there is no debug information.</returns>
        public static SequencePoint GetSourceLocation(this IMemberDefinition member)
        {
            return member switch
            {
                MethodDefinition method => method.GetSourceLocation(),
                FieldDefinition field => field.GetSourceLocation(),
                TypeDefinition type => type.GetSourceLocation(),
                _ => null,
            };
        }

        public static void AddError(this List<DiagnosticMessage> diagnostics, string message)
        {
            diagnostics.AddError((SequencePoint)null, message);
        }

        public static void AddError(this List<DiagnosticMessage> diagnostics, IMemberDefinition member, string message)
        {
            diagnostics.AddError(member?.GetSourceLocation(), message);
        }

        public static void AddError(this List<DiagnosticMessage> diagnostics, SequencePoint sequencePoint, string message)
        {
            diagnostics.Add(new DiagnosticMessage
            {
                DiagnosticType = DiagnosticType.Error,
                File = sequencePoint?.Document.Url.Replace($"{Environment.CurrentDirectory}{Path.DirectorySeparatorChar}", ""),
                Line = sequencePoint?.StartLine ?? 0,
                Column = sequencePoint?.StartColumn ?? 0,
                MessageData = $" - {message}"
            });
        }

        public static void AddWarning(this List<DiagnosticMessage> diagnostics, string message)
        {
            diagnostics.AddWarning((SequencePoint)null, message);
        }

        public static void AddWarning(this List<DiagnosticMessage> diagnostics, IMemberDefinition member, string message)
        {
            diagnostics.AddWarning(member?.GetSourceLocation(), message);
        }

        public static void AddWarning(this List<DiagnosticMessage> diagnostics, SequencePoint sequencePoint, string message)
        {
            diagnostics.Add(new DiagnosticMessage
            {
                DiagnosticType = DiagnosticType.Warning,
                File = sequencePoint?.Document.Url.Replace($"{Environment.CurrentDirectory}{Path.DirectorySeparatorChar}", ""),
                Line = sequencePoint?.StartLine ?? 0,
                Column = sequencePoint?.StartColumn ?? 0,
                MessageData = $" - {message}"
            });
        }

        public static void RemoveRecursiveReferences(this ModuleDefinition moduleDefinition)
        {
            // Weird behavior from Cecil: When importing a reference to a specific implementation of a generic
            // method, it's importing the main module as a reference into itself. This causes Unity to have issues
            // when attempting to iterate the assemblies to discover unit tests, as it goes into infinite recursion
            // and eventually hits a stack overflow. I wasn't able to find any way to stop Cecil from importing the module
            // into itself, so at the end of it all, we're just going to go back and remove it again.
            var moduleName = moduleDefinition.Name;
            if (moduleName.EndsWith(".dll") || moduleName.EndsWith(".exe"))
            {
                moduleName = moduleName.Substring(0, moduleName.Length - 4);
            }

            foreach (var reference in moduleDefinition.AssemblyReferences)
            {
                var referenceName = reference.Name.Split(',')[0];
                if (referenceName.EndsWith(".dll") || referenceName.EndsWith(".exe"))
                {
                    referenceName = referenceName.Substring(0, referenceName.Length - 4);
                }

                if (moduleName == referenceName)
                {
                    try
                    {
                        moduleDefinition.AssemblyReferences.Remove(reference);
                        break;
                    }
                    catch (Exception)
                    {
                        //
                    }
                }
            }
        }

        public static AssemblyDefinition AssemblyDefinitionFor(ICompiledAssembly compiledAssembly, out PostProcessorAssemblyResolver assemblyResolver)
        {
            assemblyResolver = new PostProcessorAssemblyResolver(compiledAssembly);
            var readerParameters = new ReaderParameters
            {
                SymbolStream = new MemoryStream(compiledAssembly.InMemoryAssembly.PdbData),
                SymbolReaderProvider = new PortablePdbReaderProvider(),
                AssemblyResolver = assemblyResolver,
                ReflectionImporterProvider = new PostProcessorReflectionImporterProvider(),
                ReadingMode = ReadingMode.Immediate
            };

            var assemblyDefinition = AssemblyDefinition.ReadAssembly(new MemoryStream(compiledAssembly.InMemoryAssembly.PeData), readerParameters);

            //apparently, it will happen that when we ask to resolve a type that lives inside Unity.Netcode.Runtime, and we
            //are also postprocessing Unity.Netcode.Runtime, type resolving will fail, because we do not actually try to resolve
            //inside the assembly we are processing. Let's make sure we do that, so that we can use postprocessor features inside
            //Unity.Netcode.Runtime itself as well.
            assemblyResolver.AddAssemblyDefinitionBeingOperatedOn(assemblyDefinition);

            return assemblyDefinition;
        }

        private static void SearchForBaseModulesRecursive(AssemblyDefinition assemblyDefinition, PostProcessorAssemblyResolver assemblyResolver, ref ModuleDefinition unityModule, ref ModuleDefinition netcodeModule, HashSet<string> visited)
        {

            foreach (var module in assemblyDefinition.Modules)
            {
                if (module == null)
                {
                    continue;
                }

                if (unityModule != null && netcodeModule != null)
                {
                    return;
                }

                if (unityModule == null && module.Name == UnityModuleName)
                {
                    unityModule = module;
                    continue;
                }

                if (netcodeModule == null && module.Name == NetcodeModuleName)
                {
                    netcodeModule = module;
                    continue;
                }
            }
            if (unityModule != null && netcodeModule != null)
            {
                return;
            }

            foreach (var assemblyNameReference in assemblyDefinition.MainModule.AssemblyReferences)
            {
                if (assemblyNameReference == null)
                {
                    continue;
                }
                if (visited.Contains(assemblyNameReference.Name))
                {
                    continue;
                }

                visited.Add(assemblyNameReference.Name);

                var assembly = assemblyResolver.Resolve(assemblyNameReference);
                if (assembly == null)
                {
                    continue;
                }
                SearchForBaseModulesRecursive(assembly, assemblyResolver, ref unityModule, ref netcodeModule, visited);

                if (unityModule != null && netcodeModule != null)
                {
                    return;
                }
            }
        }

        public static (ModuleDefinition UnityModule, ModuleDefinition NetcodeModule) FindBaseModules(AssemblyDefinition assemblyDefinition, PostProcessorAssemblyResolver assemblyResolver)
        {
            ModuleDefinition unityModule = null;
            ModuleDefinition netcodeModule = null;
            var visited = new HashSet<string>();
            SearchForBaseModulesRecursive(assemblyDefinition, assemblyResolver, ref unityModule, ref netcodeModule, visited);

            return (unityModule, netcodeModule);
        }
    }
}
