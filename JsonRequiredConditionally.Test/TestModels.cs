// Copyright (c) 2023-2026 ktsu-dev contributors

namespace ktsu.JsonRequiredConditionally.Tests;

using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Text.Json.Serialization;

public enum Kind
{
	Basic = 0,
	Advanced = 1,
	Expert = 2,
}

public enum Mode
{
	Local = 0,
	Remote = 1,
}

/// <summary>A single sibling condition on one enum value.</summary>
public sealed class SimpleConfig
{
	public Kind Kind { get; set; }

	[JsonRequiredIfSiblingIs(nameof(Kind), Kind.Advanced)]
	public string? Tuning { get; set; }
}

/// <summary>A decorated type carrying an arbitrarily deep JSON value.</summary>
public sealed class DeepConfig
{
	public Kind Kind { get; set; }

	[JsonRequiredIfSiblingIs(nameof(Kind), Kind.Advanced)]
	public string? Tuning { get; set; }

	public JsonElement Blob { get; set; }
}

/// <summary>Two values of the same sibling: OR.</summary>
public sealed class OrConfig
{
	public Kind Kind { get; set; }

	[JsonRequiredIfSiblingIs(nameof(Kind), Kind.Advanced)]
	[JsonRequiredIfSiblingIs(nameof(Kind), Kind.Expert)]
	public string? Tuning { get; set; }
}

/// <summary>Two different siblings: AND.</summary>
public sealed class AndConfig
{
	public Kind Kind { get; set; }

	public Mode Mode { get; set; }

	[JsonRequiredIfSiblingIs(nameof(Kind), Kind.Advanced)]
	[JsonRequiredIfSiblingIs(nameof(Mode), Mode.Remote)]
	public string? Tuning { get; set; }
}

/// <summary>Explicit JSON name overriding any naming policy.</summary>
public sealed class RenamedConfig
{
	public Kind Kind { get; set; }

	[JsonPropertyName("tuning_value")]
	[JsonRequiredIfSiblingIs(nameof(Kind), Kind.Advanced)]
	public string? Tuning { get; set; }
}

/// <summary>No attributes at all; must bypass the converter entirely.</summary>
public sealed class PlainConfig
{
	public Kind Kind { get; set; }

	public string? Tuning { get; set; }
}

/// <summary>Names a sibling that does not exist.</summary>
public sealed class BrokenConfig
{
	public Kind Kind { get; set; }

	[JsonRequiredIfSiblingIs("NoSuchMember", Kind.Advanced)]
	public string? Tuning { get; set; }
}

/// <summary>Base type whose sibling a derived type hides with a differently-typed member.</summary>
public class HidingBaseConfig
{
	public object? Kind { get; set; }
}

/// <summary>
/// Hides the base sibling with `new`. The hiding member has a different type than the hidden one,
/// which is what makes <see cref="Type.GetProperty(string, System.Reflection.BindingFlags)"/> report
/// an ambiguous match instead of silently resolving to the most-derived member.
/// </summary>
public sealed class HidingConfig : HidingBaseConfig
{
	public new Kind Kind { get; set; }

	[JsonRequiredIfSiblingIs(nameof(Kind), Kind.Advanced)]
	public string? Tuning { get; set; }
}

/// <summary>Root of a hierarchy whose sibling is hidden one level down, not on the leaf.</summary>
public class IntermediateHidingRootConfig
{
	public int Kind { get; set; }
}

/// <summary>Hides the root's sibling with `new` and a different type.</summary>
public class IntermediateHidingMiddleConfig : IntermediateHidingRootConfig
{
	public new Kind Kind { get; set; }
}

/// <summary>
/// Names the sibling hidden on <see cref="IntermediateHidingMiddleConfig"/>, so the ambiguous
/// match has to be resolved below the leaf, which declares no <c>Kind</c> of its own.
/// </summary>
public sealed class IntermediateHidingConfig : IntermediateHidingMiddleConfig
{
	[JsonRequiredIfSiblingIs(nameof(Kind), Kind.Advanced)]
	public string? Tuning { get; set; }
}

/// <summary>A dictionary whose own key comparer ignores case.</summary>
public sealed class CaseInsensitiveDictionary : Dictionary<string, SimpleConfig>
{
	public CaseInsensitiveDictionary()
		: base(StringComparer.OrdinalIgnoreCase)
	{
	}
}

/// <summary>A holder of a dictionary whose own key comparer ignores case.</summary>
public sealed class CaseInsensitiveDictionaryHolder
{
	[SuppressMessage("Usage", "CA2227:Collection properties should be read only", Justification = "Test fixture round-trips through JSON deserialization, which requires a settable collection property.")]
	public CaseInsensitiveDictionary Map { get; set; } = [];
}

/// <summary>
/// An order-only comparer that ignores case. It is deliberately not a <see cref="StringComparer"/>,
/// so it offers no <see cref="IEqualityComparer{T}"/> for a sorted collection to expose.
/// </summary>
public static class CaseInsensitiveOrder
{
	public static IComparer<string> Instance { get; } = Comparer<string>.Create(
		(left, right) => string.Compare(left, right, StringComparison.OrdinalIgnoreCase));
}

/// <summary>A sorted dictionary whose own key comparer is an order-only comparer that ignores case.</summary>
public sealed class CaseInsensitiveSortedDictionary : SortedDictionary<string, SimpleConfig>
{
	public CaseInsensitiveSortedDictionary()
		: base(CaseInsensitiveOrder.Instance)
	{
	}
}

/// <summary>A holder of a sorted dictionary whose own key comparer ignores case.</summary>
public sealed class CaseInsensitiveSortedDictionaryHolder
{
	[SuppressMessage("Usage", "CA2227:Collection properties should be read only", Justification = "Test fixture round-trips through JSON deserialization, which requires a settable collection property.")]
	public CaseInsensitiveSortedDictionary Map { get; set; } = [];
}

/// <summary>An equality comparer that treats two integers as equal when they agree modulo 10.</summary>
public sealed class ModTenEquality : IEqualityComparer<int>
{
	public static ModTenEquality Instance { get; } = new();

	public bool Equals(int x, int y) => x % 10 == y % 10;

	public int GetHashCode(int obj) => obj % 10;
}

/// <summary>An order-only comparer that orders integers by their value modulo 10.</summary>
public static class ModTenOrder
{
	public static IComparer<int> Instance { get; } = Comparer<int>.Create((left, right) => (left % 10).CompareTo(right % 10));
}

/// <summary>An int-keyed dictionary whose own key comparer folds keys modulo 10.</summary>
public sealed class ModTenDictionary : Dictionary<int, SimpleConfig>
{
	public ModTenDictionary()
		: base(ModTenEquality.Instance)
	{
	}
}

/// <summary>A holder of an int-keyed dictionary whose own key comparer folds keys modulo 10.</summary>
public sealed class ModTenDictionaryHolder
{
	[SuppressMessage("Usage", "CA2227:Collection properties should be read only", Justification = "Test fixture round-trips through JSON deserialization, which requires a settable collection property.")]
	public ModTenDictionary Map { get; set; } = [];
}

/// <summary>An int-keyed sorted dictionary whose own order-only key comparer folds keys modulo 10.</summary>
public sealed class ModTenSortedDictionary : SortedDictionary<int, SimpleConfig>
{
	public ModTenSortedDictionary()
		: base(ModTenOrder.Instance)
	{
	}
}

/// <summary>A holder of an int-keyed sorted dictionary whose own key comparer folds keys modulo 10.</summary>
public sealed class ModTenSortedDictionaryHolder
{
	[SuppressMessage("Usage", "CA2227:Collection properties should be read only", Justification = "Test fixture round-trips through JSON deserialization, which requires a settable collection property.")]
	public ModTenSortedDictionary Map { get; set; } = [];
}

/// <summary>A sorted list whose own key comparer is an order-only comparer that ignores case.</summary>
public sealed class CaseInsensitiveSortedList : SortedList<string, SimpleConfig>
{
	public CaseInsensitiveSortedList()
		: base(CaseInsensitiveOrder.Instance)
	{
	}
}

/// <summary>A holder of a sorted list whose own key comparer ignores case.</summary>
public sealed class CaseInsensitiveSortedListHolder
{
	[SuppressMessage("Usage", "CA2227:Collection properties should be read only", Justification = "Test fixture round-trips through JSON deserialization, which requires a settable collection property.")]
	public CaseInsensitiveSortedList Map { get; set; } = [];
}

/// <summary>Holds a decorated child, to prove nested validation runs.</summary>
public sealed class OuterConfig
{
	public string? Label { get; set; }

	public SimpleConfig? Child { get; set; }
}

/// <summary>Holds decorated children in collections.</summary>
public sealed class CollectionConfig
{
	[SuppressMessage("Design", "CA1002:Do not expose generic lists", Justification = "Test fixture round-trips through JSON deserialization, which requires a settable collection property.")]
	[SuppressMessage("Usage", "CA2227:Collection properties should be read only", Justification = "Test fixture round-trips through JSON deserialization, which requires a settable collection property.")]
	public List<SimpleConfig> Items { get; set; } = [];

	[SuppressMessage("Usage", "CA2227:Collection properties should be read only", Justification = "Test fixture round-trips through JSON deserialization, which requires a settable collection property.")]
	public Dictionary<string, SimpleConfig> Lookup { get; set; } = [];
}

/// <summary>Holds decorated children in a collection that yields them in reverse payload order.</summary>
public sealed class StackConfig
{
	[SuppressMessage("Usage", "CA2227:Collection properties should be read only", Justification = "Test fixture round-trips through JSON deserialization, which requires a settable collection property.")]
	public Stack<SimpleConfig> Items { get; set; } = new();
}

/// <summary>Holds decorated children in a collection that yields them in comparer order.</summary>
public sealed class SortedSetConfig
{
	[SuppressMessage("Usage", "CA2227:Collection properties should be read only", Justification = "Test fixture round-trips through JSON deserialization, which requires a settable collection property.")]
	public SortedSet<SortableConfig> Items { get; set; } = [];
}

/// <summary>
/// Holds decorated children in an <see cref="System.Collections.Immutable.ImmutableSortedSet{T}"/>, which is
/// an IList but keeps its items in comparer order rather than payload order.
/// </summary>
public sealed class ImmutableSortedSetConfig
{
	public System.Collections.Immutable.ImmutableSortedSet<SortableConfig> Items { get; set; } = [];
}

/// <summary>Holds decorated children in a set, which is not an IList.</summary>
public sealed class HashSetConfig
{
	[SuppressMessage("Usage", "CA2227:Collection properties should be read only", Justification = "Test fixture round-trips through JSON deserialization, which requires a settable collection property.")]
	public HashSet<SimpleConfig> Items { get; set; } = [];
}

/// <summary>Holds decorated children in a queue, which is not an IList.</summary>
public sealed class QueueConfig
{
	[SuppressMessage("Usage", "CA2227:Collection properties should be read only", Justification = "Test fixture round-trips through JSON deserialization, which requires a settable collection property.")]
	public Queue<SimpleConfig> Items { get; set; } = new();
}

/// <summary>Holds decorated children in a linked list, which is not an IList.</summary>
public sealed class LinkedListConfig
{
	[SuppressMessage("Usage", "CA2227:Collection properties should be read only", Justification = "Test fixture round-trips through JSON deserialization, which requires a settable collection property.")]
	public LinkedList<SimpleConfig> Items { get; set; } = new();
}

/// <summary>Holds decorated children behind the ISet interface.</summary>
public sealed class SetInterfaceConfig
{
	[SuppressMessage("Usage", "CA2227:Collection properties should be read only", Justification = "Test fixture round-trips through JSON deserialization, which requires a settable collection property.")]
	public ISet<SimpleConfig> Items { get; set; } = new HashSet<SimpleConfig>();
}

/// <summary>Holds not-empty-decorated children in a stack, which reorders them.</summary>
public sealed class NotEmptyStackConfig
{
	[SuppressMessage("Usage", "CA2227:Collection properties should be read only", Justification = "Test fixture round-trips through JSON deserialization, which requires a settable collection property.")]
	public Stack<NotEmptyStringConfig> Items { get; set; } = new();
}

/// <summary>A decorated child ordered by a member unrelated to its payload position.</summary>
[SuppressMessage("Design", "CA1036:Override methods on comparable types", Justification = "Test fixture implements IComparable only to give SortedSet a deterministic order that differs from payload order.")]
public sealed class SortableConfig : IComparable<SortableConfig>
{
	public int Rank { get; set; }

	public Kind Kind { get; set; }

	[JsonRequiredIfSiblingIs(nameof(Kind), Kind.Advanced)]
	public string? Tuning { get; set; }

	public int CompareTo(SortableConfig? other) => other is null ? 1 : Rank.CompareTo(other.Rank);
}

/// <summary>Mutually recursive with <see cref="NodeB"/>.</summary>
public sealed class NodeA
{
	public Kind Kind { get; set; }

	[JsonRequiredIfSiblingIs(nameof(Kind), Kind.Advanced)]
	public string? Tuning { get; set; }

	public NodeB? Next { get; set; }
}

/// <summary>Mutually recursive with <see cref="NodeA"/>.</summary>
public sealed class NodeB
{
	public Mode Mode { get; set; }

	[JsonRequiredIfSiblingIs(nameof(Mode), Mode.Remote)]
	public string? Endpoint { get; set; }

	public NodeA? Next { get; set; }
}

/// <summary>Directly self-referential — the case the previous design silently skipped.</summary>
public sealed class TreeNode
{
	public Kind Kind { get; set; }

	[JsonRequiredIfSiblingIs(nameof(Kind), Kind.Advanced)]
	public string? Tuning { get; set; }

	public TreeNode? Child { get; set; }
}

/// <summary>Self-referential through a collection.</summary>
public sealed class BranchNode
{
	public Kind Kind { get; set; }

	[JsonRequiredIfSiblingIs(nameof(Kind), Kind.Advanced)]
	public string? Tuning { get; set; }

	[SuppressMessage("Usage", "CA2227:Collection properties should be read only", Justification = "Test fixture requires a settable collection for deserialization.")]
	[SuppressMessage("Design", "CA1002:Do not expose generic lists", Justification = "Test fixture mirrors the shape a consumer would write.")]
	public List<BranchNode> Children { get; set; } = [];
}

/// <summary>Holds an object-typed member that materializes as a boxed <see cref="System.Text.Json.JsonElement"/>.</summary>
public sealed class PayloadConfig
{
	public Kind Kind { get; set; }

	[JsonRequiredIfSiblingIs(nameof(Kind), Kind.Advanced)]
	public string? Tuning { get; set; }

	public object? Payload { get; set; }
}

/// <summary>
/// A member excluded from serialization whose name collides with an unrelated JSON property. Also
/// carries a directly-decorated member so the type is genuinely claimed by the factory -- otherwise
/// nothing here would ever reach the converter at all, since the only other member is ignored.
/// </summary>
public sealed class IgnoredMemberConfig
{
	public Kind Kind { get; set; }

	[JsonRequiredIfSiblingIs(nameof(Kind), Kind.Advanced)]
	public string? Tuning { get; set; }

	[JsonIgnore]
	public SimpleConfig Hidden { get; set; } = new() { Kind = Kind.Advanced };
}

/// <summary>Holds a decorated child behind a non-string-keyed dictionary.</summary>
public sealed class IntKeyedDictionaryConfig
{
	[SuppressMessage("Usage", "CA2227:Collection properties should be read only", Justification = "Test fixture round-trips through JSON deserialization, which requires a settable collection property.")]
	public Dictionary<int, SimpleConfig> Items { get; set; } = [];
}

/// <summary>Holds a decorated child behind a dictionary with a caller-chosen key type.</summary>
/// <typeparam name="TKey">The dictionary's key type.</typeparam>
public sealed class KeyedDictionaryConfig<TKey>
	where TKey : notnull
{
	[SuppressMessage("Usage", "CA2227:Collection properties should be read only", Justification = "Test fixture round-trips through JSON deserialization, which requires a settable collection property.")]
	public Dictionary<TKey, SimpleConfig> Map { get; set; } = [];
}

/// <summary>Holds a decorated child through a <c>[JsonInclude]</c>d internal property.</summary>
public sealed class IncludedNonPublicMemberConfig
{
	public SimpleConfig Public { get; set; } = new();

	[JsonInclude]
	internal SimpleConfig? Secret { get; set; }
}

/// <summary>
/// A public field, pre-seeded via its initializer, that deserialization under default options
/// (<c>IncludeFields = false</c>) never touches.
/// </summary>
public sealed class FieldHolderConfig
{
	public Kind Kind { get; set; }

	[JsonRequiredIfSiblingIs(nameof(Kind), Kind.Advanced)]
	public string? Tuning { get; set; }

	[SuppressMessage("Design", "CA1051:Do not declare visible instance fields", Justification = "Test fixture specifically exercises the default IncludeFields=false behavior for public fields, which requires an actual field.")]
	public SimpleConfig Child = new() { Kind = Kind.Advanced };
}

/// <summary>A get-only property, pre-seeded via its initializer, that deserialization never populates.</summary>
public sealed class ReadOnlyPropertyConfig
{
	public Kind Kind { get; set; }

	[JsonRequiredIfSiblingIs(nameof(Kind), Kind.Advanced)]
	public string? Tuning { get; set; }

	public SimpleConfig ReadOnlyChild { get; } = new() { Kind = Kind.Advanced };
}

/// <summary>Base type whose object-valued member a derived type hides with `new`.</summary>
public class HidingBaseObjectConfig
{
	public SimpleConfig Payload { get; set; } = new();
}

/// <summary>
/// Hides the base member with `new`, to prove the walk validates the JSON "Payload" property
/// exactly once -- via the most-derived member System.Text.Json itself resolves to -- rather than
/// once per hidden/hiding member pair.
/// </summary>
public sealed class HidingObjectConfig : HidingBaseObjectConfig
{
	public new SimpleConfig Payload { get; set; } = new();
}

/// <summary>
/// A get-only property bound to a deserialization constructor parameter -- unlike
/// <see cref="ReadOnlyPropertyConfig"/>'s initializer-only property, System.Text.Json genuinely
/// populates <see cref="Child"/> from the JSON payload via the constructor.
/// </summary>
public sealed class CtorHolder(SimpleConfig child)
{
	public SimpleConfig Child { get; } = child;

	public Kind Kind { get; set; }

	[JsonRequiredIfSiblingIs(nameof(Kind), Kind.Advanced)]
	public string? Tuning { get; set; }
}

/// <summary>
/// A constructor-bound property that is the *only* path from this type to a decorated type --
/// proving eligibility reaches through it too, not just descent.
/// </summary>
public sealed class CtorOnlyPathHolder(SimpleConfig child)
{
	public SimpleConfig Child { get; } = child;
}

/// <summary>A type whose only decorated member is non-public, made visible to System.Text.Json via <c>[JsonInclude]</c>.</summary>
public sealed class InternalDecoratedMemberConfig
{
	public Kind Kind { get; set; }

	[JsonInclude]
	[JsonRequiredIfSiblingIs(nameof(Kind), Kind.Advanced)]
	internal string? Tuning { get; set; }
}

/// <summary>
/// Decoy shape: an explicit <c>[JsonConstructor]</c> on the parameterless constructor must win
/// over a convenience overload that merely happens to have a same-named parameter as the get-only
/// <see cref="Child"/> property -- System.Text.Json never touches <see cref="Child"/>, so its
/// initializer value must survive deserialization untouched.
/// </summary>
public sealed class JsonConstructorPreferredHolder
{
	[JsonConstructor]
	public JsonConstructorPreferredHolder()
	{
	}

	public JsonConstructorPreferredHolder(SimpleConfig child) => Child = child;

	public Kind Kind { get; set; }

	[JsonRequiredIfSiblingIs(nameof(Kind), Kind.Advanced)]
	public string? Tuning { get; set; }

	public SimpleConfig Child { get; } = new() { Kind = Kind.Advanced };
}

/// <summary>
/// Decoy shape: a public parameterless constructor is preferred by System.Text.Json over a
/// convenience overload even without <c>[JsonConstructor]</c>, for the same reason as
/// <see cref="JsonConstructorPreferredHolder"/>.
/// </summary>
public sealed class ParameterlessPreferredHolder
{
	public ParameterlessPreferredHolder()
	{
	}

	public ParameterlessPreferredHolder(SimpleConfig child) => Child = child;

	public Kind Kind { get; set; }

	[JsonRequiredIfSiblingIs(nameof(Kind), Kind.Advanced)]
	public string? Tuning { get; set; }

	public SimpleConfig Child { get; } = new() { Kind = Kind.Advanced };
}

/// <summary>Constructor-parameterized, to prove evaluation happens after materialization.</summary>
public sealed record RecordConfig(
	Kind Kind,
	[property: JsonRequiredIfSiblingIs(nameof(Kind), Kind.Advanced)] string? Tuning);

/// <summary>Two independently violated members, to prove violations aggregate.</summary>
public sealed class MultiViolationConfig
{
	public Kind Kind { get; set; }

	[JsonRequiredIfSiblingIs(nameof(Kind), Kind.Advanced)]
	public string? Tuning { get; set; }

	[JsonRequiredIfSiblingIs(nameof(Kind), Kind.Advanced)]
	public string? Host { get; set; }
}

/// <summary>The zero enum value is a meaningful case, so an absent sibling matches it.</summary>
public sealed class ZeroValueConfig
{
	public Kind Kind { get; set; }

	[JsonRequiredIfSiblingIs(nameof(Kind), Kind.Basic)]
	public string? Name { get; set; }
}

/// <summary>A null-valued sibling condition.</summary>
public sealed class NullSiblingConfig
{
	public string? Kind { get; set; }

	[JsonRequiredIfSiblingIs(nameof(Kind), null)]
	public string? Fallback { get; set; }
}

/// <summary>Polymorphic base whose derived type carries the decorated member.</summary>
[JsonDerivedType(typeof(DecoratedShape), "decorated")]
public class ShapeBase
{
	public string? Label { get; set; }
}

/// <summary>
/// A derived type in a polymorphic hierarchy that also carries a decorated member. Claiming it
/// breaks System.Text.Json's polymorphic metadata handling outright, on both read and write.
/// </summary>
public sealed class DecoratedShape : ShapeBase
{
	public Kind Kind { get; set; }

	[JsonRequiredIfSiblingIs(nameof(Kind), Kind.Advanced)]
	public string? Tuning { get; set; }
}

/// <summary>Polymorphic base whose derived type merely holds a decorated, non-polymorphic child.</summary>
[JsonDerivedType(typeof(HolderShape), "holder")]
public class HolderShapeBase
{
	public string? Label { get; set; }
}

/// <summary>Reaches a decorated type only through a plain, non-polymorphic member.</summary>
public sealed class HolderShape : HolderShapeBase
{
	public SimpleConfig? Child { get; set; }
}

/// <summary>
/// A polymorphic collection whose elements reach a decorated type. Claiming it would hand System.Text.Json
/// a custom converter for a derived type, which cannot read or write <c>$type</c>/<c>$values</c> metadata.
/// </summary>
[JsonDerivedType(typeof(PolymorphicConfigList), "base")]
[JsonDerivedType(typeof(SpecialConfigList), "special")]
[SuppressMessage("Design", "CA1002:Do not expose generic lists", Justification = "Test fixture specifically exercises a polymorphic List<T> subclass.")]
[SuppressMessage("Naming", "CA1710:Identifiers should have correct suffix", Justification = "Test fixture name describes the scenario.")]
public class PolymorphicConfigList : List<SimpleConfig>
{
}

/// <summary>The derived type of <see cref="PolymorphicConfigList"/>.</summary>
[SuppressMessage("Naming", "CA1710:Identifiers should have correct suffix", Justification = "Test fixture name describes the scenario.")]
public sealed class SpecialConfigList : PolymorphicConfigList
{
}

/// <summary>
/// A type whose only decorated member is a plain public field, so it is invisible to a probe
/// configured with <c>IncludeFields = false</c>.
/// </summary>
public sealed class FieldDecoratedConfig
{
	public Kind Kind { get; set; }

	[SuppressMessage("Design", "CA1051:Do not declare visible instance fields", Justification = "Test fixture specifically exercises a plain public field as the decorated member, which requires an actual field.")]
	[JsonRequiredIfSiblingIs(nameof(Kind), Kind.Advanced)]
	public string? Tuning;
}

/// <summary>A doubly-nested sequence holding a decorated element type.</summary>
public sealed class GridConfig
{
	[SuppressMessage("Design", "CA1002:Do not expose generic lists", Justification = "Test fixture round-trips through JSON deserialization, which requires a settable collection property.")]
	[SuppressMessage("Usage", "CA2227:Collection properties should be read only", Justification = "Test fixture round-trips through JSON deserialization, which requires a settable collection property.")]
	public List<List<SimpleConfig>> Grid { get; set; } = [];
}

/// <summary>A dictionary of sequences holding a decorated element type.</summary>
public sealed class BucketConfig
{
	[SuppressMessage("Design", "CA1002:Do not expose generic lists", Justification = "Test fixture round-trips through JSON deserialization, which requires a settable collection property.")]
	[SuppressMessage("Usage", "CA2227:Collection properties should be read only", Justification = "Test fixture round-trips through JSON deserialization, which requires a settable collection property.")]
	public Dictionary<string, List<SimpleConfig>> Buckets { get; set; } = [];
}

/// <summary>A sequence declared as <see cref="IEnumerable{T}"/> holding a decorated element type.</summary>
public sealed class EnumerableHolder
{
	public IEnumerable<SimpleConfig>? Items { get; init; }
}

/// <summary>A dictionary declared as <see cref="IDictionary{TKey, TValue}"/> holding a decorated value type.</summary>
public sealed class InterfaceDictionaryHolder
{
	public IDictionary<string, SimpleConfig>? Map { get; init; }
}

/// <summary>A dictionary declared as <see cref="IReadOnlyDictionary{TKey, TValue}"/> holding a decorated value type.</summary>
public sealed class ReadOnlyDictionaryHolder
{
	public IReadOnlyDictionary<string, SimpleConfig>? Map { get; init; }
}

/// <summary>A struct carrying a rule, reached only through <see cref="Nullable{T}"/> by its holders.</summary>
[SuppressMessage("Performance", "CA1815:Override equals and operator equals on value types", Justification = "Test fixture is never compared for equality; adding members would obscure the exact struct shape the fixture exists to reproduce.")]
public struct DecoratedStruct
{
	public Kind Kind { get; set; }

	[JsonRequiredIfSiblingIs(nameof(Kind), Kind.Advanced)]
	public string? Tuning { get; set; }
}

/// <summary>A holder whose only path to a decorated type is a nullable struct member.</summary>
public sealed class NullableStructHolder
{
	public DecoratedStruct? Inner { get; set; }
}

/// <summary>A holder whose only path to a decorated type is a sequence of nullable structs.</summary>
public sealed class NullableStructListHolder
{
	[SuppressMessage("Design", "CA1002:Do not expose generic lists", Justification = "Test fixture round-trips through JSON deserialization, which requires a settable collection property.")]
	[SuppressMessage("Usage", "CA2227:Collection properties should be read only", Justification = "Test fixture round-trips through JSON deserialization, which requires a settable collection property.")]
	public List<DecoratedStruct?> Items { get; set; } = [];
}

/// <summary>
/// A struct whose rule is armed by its own CLR default (<see cref="Kind.Basic"/> is zero), so a
/// never-populated instance of it looks like a violation to any walk that descends into it.
/// </summary>
[SuppressMessage("Performance", "CA1815:Override equals and operator equals on value types", Justification = "Test fixture is never compared for equality; adding members would obscure the exact struct shape the fixture exists to reproduce.")]
public struct ZeroArmedStruct
{
	public Kind Kind { get; set; }

	[JsonRequiredIfSiblingIs(nameof(Kind), Kind.Basic)]
	public string? Name { get; set; }
}

/// <summary>
/// A struct with no explicit parameterless constructor, exactly one public parameterized
/// constructor, and a value-typed get-only property. System.Text.Json uses the implicit
/// parameterless constructor for value types, so <see cref="Inner"/> is never populated.
/// </summary>
[SuppressMessage("Performance", "CA1815:Override equals and operator equals on value types", Justification = "Test fixture is never compared for equality; adding members would obscure the exact struct shape the fixture exists to reproduce.")]
public struct ConstructorlessValueHolder(ZeroArmedStruct inner)
{
	public ZeroArmedStruct Inner { get; } = inner;

	public Kind Kind { get; set; }

	[JsonRequiredIfSiblingIs(nameof(Kind), Kind.Advanced)]
	public string? Tuning { get; set; }
}

/// <summary>A <c>long</c> sibling matched by an <c>int</c> attribute argument.</summary>
public sealed class LongSiblingConfig
{
	public long Count { get; set; }

	[JsonRequiredIfSiblingIs(nameof(Count), 1)]
	public string? Detail { get; set; }
}

/// <summary>A <c>short</c> sibling matched by an <c>int</c> attribute argument.</summary>
public sealed class ShortSiblingConfig
{
	public short Count { get; set; }

	[JsonRequiredIfSiblingIs(nameof(Count), 1)]
	public string? Detail { get; set; }
}

/// <summary>A <c>byte</c> sibling matched by an <c>int</c> attribute argument.</summary>
public sealed class ByteSiblingConfig
{
	public byte Count { get; set; }

	[JsonRequiredIfSiblingIs(nameof(Count), 1)]
	public string? Detail { get; set; }
}

/// <summary>An enum sibling matched by its member name written as a string.</summary>
public sealed class EnumNameSiblingConfig
{
	public Kind Kind { get; set; }

	[JsonRequiredIfSiblingIs(nameof(Kind), "Advanced")]
	public string? Tuning { get; set; }
}

/// <summary>A sibling whose type the attribute's value can never be converted to.</summary>
public sealed class UnconvertibleSiblingConfig
{
	public Guid Id { get; set; }

	[JsonRequiredIfSiblingIs(nameof(Id), 1)]
	public string? Detail { get; set; }
}

/// <summary>An <c>int</c> sibling compared against a constant no <c>int</c> can equal.</summary>
public sealed class FractionalSiblingConfig
{
	public int Count { get; set; }

	[JsonRequiredIfSiblingIs(nameof(Count), 2.4)]
	public string? Detail { get; set; }
}

/// <summary>An <c>int</c> sibling compared against a whole constant written as a <c>double</c>.</summary>
public sealed class WholeDoubleSiblingConfig
{
	public int Count { get; set; }

	[JsonRequiredIfSiblingIs(nameof(Count), 2.0)]
	public string? Detail { get; set; }
}

/// <summary>A <c>double</c> sibling compared against a <c>float</c> constant no double equals exactly.</summary>
public sealed class FloatConstantDoubleSiblingConfig
{
	public double Ratio { get; set; }

	[JsonRequiredIfSiblingIs(nameof(Ratio), 0.1f)]
	public string? Tuning { get; set; }
}

/// <summary>A <c>float</c> sibling compared against a <c>double</c> constant no float equals exactly.</summary>
public sealed class DoubleConstantFloatSiblingConfig
{
	public float Ratio { get; set; }

	[JsonRequiredIfSiblingIs(nameof(Ratio), 0.1)]
	public string? Tuning { get; set; }
}

/// <summary>A <c>double</c> sibling compared against a <c>float</c> constant both types hold exactly.</summary>
public sealed class ExactFloatConstantDoubleSiblingConfig
{
	public double Ratio { get; set; }

	[JsonRequiredIfSiblingIs(nameof(Ratio), 0.5f)]
	public string? Tuning { get; set; }
}

/// <summary>A <c>float</c> sibling compared against a <c>double</c> constant both types hold exactly.</summary>
public sealed class ExactDoubleConstantFloatSiblingConfig
{
	public float Ratio { get; set; }

	[JsonRequiredIfSiblingIs(nameof(Ratio), 0.5)]
	public string? Tuning { get; set; }
}

/// <summary>A <c>float</c> sibling compared against a <c>double</c> constant beyond the range of <c>float</c>.</summary>
public sealed class OutOfRangeDoubleConstantFloatSiblingConfig
{
	public float Ratio { get; set; }

	[JsonRequiredIfSiblingIs(nameof(Ratio), 1e300)]
	public string? Tuning { get; set; }
}

/// <summary>
/// A holder with a get-only child, used to drive the <c>JsonObjectCreationHandling</c> guard.
/// </summary>
/// <remarks>
/// The object-creation handling is applied by a resolver modifier rather than by
/// <c>[JsonObjectCreationHandling]</c>, because that attribute postdates net7.0's in-box
/// System.Text.Json and this test project is compiled once for every framework in the matrix. The
/// guard reads the resolved contract rather than the attribute, so both routes reach the same code.
/// This type carries its own decorated member so it is claimed independently of the get-only child:
/// the guard tests therefore exercise the guard rather than eligibility.
/// </remarks>
public sealed class PopulateGuardHolder
{
	public Kind Kind { get; set; }

	[JsonRequiredIfSiblingIs(nameof(Kind), Kind.Advanced)]
	public string? Tuning { get; set; }

	public SimpleConfig Child { get; } = new();
}

/// <summary>
/// A holder whose only route to a decorated member is a get-only property, so it is claimed only
/// when that property counts as populated.
/// </summary>
public sealed class GetOnlyChildHolder
{
	public SimpleConfig Child { get; } = new();
}

/// <summary>A decorated string member.</summary>
public sealed class NotEmptyStringConfig
{
	[JsonRequiredAndNotEmpty]
	public string? Name { get; set; }
}

/// <summary>
/// A type whose only decorated member is a plain public field carrying
/// <see cref="JsonRequiredAndNotEmptyAttribute"/>, so it is invisible to a probe configured with
/// <c>IncludeFields = false</c>.
/// </summary>
public sealed class NotEmptyFieldDecoratedConfig
{
	[SuppressMessage("Design", "CA1051:Do not declare visible instance fields", Justification = "Test fixture specifically exercises a plain public field as the decorated member, which requires an actual field.")]
	[JsonRequiredAndNotEmpty]
	public string? Name;
}

/// <summary>A decorated list member.</summary>
public sealed class NotEmptyListConfig
{
	[SuppressMessage("Design", "CA1002:Do not expose generic lists", Justification = "Test fixture round-trips through JSON deserialization, which requires a settable collection property.")]
	[SuppressMessage("Usage", "CA2227:Collection properties should be read only", Justification = "Test fixture round-trips through JSON deserialization, which requires a settable collection property.")]
	[JsonRequiredAndNotEmpty]
	public List<string>? Items { get; set; }
}

/// <summary>A decorated set member.</summary>
public sealed class NotEmptySetConfig
{
	[SuppressMessage("Usage", "CA2227:Collection properties should be read only", Justification = "Test fixture round-trips through JSON deserialization, which requires a settable collection property.")]
	[JsonRequiredAndNotEmpty]
	public HashSet<string>? Tags { get; set; }
}

/// <summary>A decorated array member.</summary>
public sealed class NotEmptyArrayConfig
{
	[SuppressMessage("Performance", "CA1819:Properties should not return arrays", Justification = "Test fixture round-trips through JSON deserialization, which requires a settable array property.")]
	[JsonRequiredAndNotEmpty]
	public string[]? Values { get; set; }
}

/// <summary>A decorated dictionary member, which arrives as a JSON object.</summary>
public sealed class NotEmptyDictionaryConfig
{
	[SuppressMessage("Usage", "CA2227:Collection properties should be read only", Justification = "Test fixture round-trips through JSON deserialization, which requires a settable collection property.")]
	[JsonRequiredAndNotEmpty]
	public Dictionary<string, string>? Lookup { get; set; }
}

/// <summary>A decorated non-nullable int: present is always non-empty.</summary>
public sealed class NotEmptyIntConfig
{
	[JsonRequiredAndNotEmpty]
	public int Count { get; set; }
}

/// <summary>A decorated nullable int: an explicit null is empty.</summary>
public sealed class NotEmptyNullableIntConfig
{
	[JsonRequiredAndNotEmpty]
	public int? Count { get; set; }
}

/// <summary>A decorated member renamed in the payload.</summary>
public sealed class NotEmptyRenamedConfig
{
	[JsonPropertyName("tuning_name")]
	[JsonRequiredAndNotEmpty]
	public string? Tuning { get; set; }
}

/// <summary>Both attributes on one member, to pin deduplication of an absent path.</summary>
public sealed class NotEmptyAndConditionalConfig
{
	public Kind Kind { get; set; }

	[JsonRequiredIfSiblingIs(nameof(Kind), Kind.Advanced)]
	[JsonRequiredAndNotEmpty]
	public string? Tuning { get; set; }
}

/// <summary>A holder whose only decorated member sits one level down.</summary>
public sealed class NotEmptyHolder
{
	public NotEmptyStringConfig? Child { get; set; }
}

/// <summary>A holder whose decorated member is reachable only through a collection.</summary>
public sealed class NotEmptySequenceHolder
{
	[SuppressMessage("Design", "CA1002:Do not expose generic lists", Justification = "Test fixture round-trips through JSON deserialization, which requires a settable collection property.")]
	[SuppressMessage("Usage", "CA2227:Collection properties should be read only", Justification = "Test fixture round-trips through JSON deserialization, which requires a settable collection property.")]
	public List<NotEmptyStringConfig>? Children { get; set; }
}

/// <summary>A holder whose decorated member is reachable only through a dictionary.</summary>
public sealed class NotEmptyDictionaryHolder
{
	[SuppressMessage("Usage", "CA2227:Collection properties should be read only", Justification = "Test fixture round-trips through JSON deserialization, which requires a settable collection property.")]
	public Dictionary<string, NotEmptyStringConfig>? Lookup { get; set; }
}

/// <summary>A holder whose decorated member is reachable only through nested collections.</summary>
public sealed class NotEmptyNestedSequenceHolder
{
	[SuppressMessage("Design", "CA1002:Do not expose generic lists", Justification = "Test fixture round-trips through JSON deserialization, which requires a settable collection property.")]
	[SuppressMessage("Usage", "CA2227:Collection properties should be read only", Justification = "Test fixture round-trips through JSON deserialization, which requires a settable collection property.")]
	public List<List<NotEmptyStringConfig>>? Grid { get; set; }

	[SuppressMessage("Performance", "CA1819:Properties should not return arrays", Justification = "Test fixture round-trips through JSON deserialization, which requires a settable array property.")]
	public NotEmptyStringConfig[][]? Jagged { get; set; }
}

/// <summary>A string-like type behind its own converter, whose CLR shape the walk cannot see.</summary>
public sealed record class Label(string Value);

/// <summary>Serializes <see cref="Label"/> as a bare JSON string.</summary>
public sealed class LabelJsonConverter : JsonConverter<Label>
{
	public override Label Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
		new(reader.GetString() ?? string.Empty);

	public override void Write(Utf8JsonWriter writer, Label value, JsonSerializerOptions options)
	{
		ArgumentNullException.ThrowIfNull(writer);
		ArgumentNullException.ThrowIfNull(value);

		writer.WriteStringValue(value.Value);
	}
}

/// <summary>A decorated member whose type carries its own converter.</summary>
public sealed class NotEmptyConvertedConfig
{
	[JsonConverter(typeof(LabelJsonConverter))]
	[JsonRequiredAndNotEmpty]
	public Label? Label { get; set; }
}

/// <summary>Base declaration of a decorated virtual property under [JsonRequiredAndNotEmpty].</summary>
public class OverrideNotEmptyBase
{
	[JsonRequiredAndNotEmpty]
	public virtual string? Name { get; set; }
}

/// <summary>Overrides the decorated property, its only decorated member.</summary>
public class OverrideNotEmptyDerived : OverrideNotEmptyBase
{
	public override string? Name { get; set; }
}

/// <summary>Overrides the decorated property alongside another, directly decorated member.</summary>
public class OverrideNotEmptyDerivedWithOther : OverrideNotEmptyBase
{
	public override string? Name { get; set; }

	[JsonRequiredAndNotEmpty]
	public string? Other { get; set; }
}

/// <summary>Base declaration of a decorated virtual property under [JsonRequiredIfSiblingIs].</summary>
public class OverrideSiblingBase
{
	public int Mode { get; set; }

	[JsonRequiredIfSiblingIs(nameof(Mode), 1)]
	public virtual string? Tuning { get; set; }
}

/// <summary>Overrides the decorated property, its only decorated member.</summary>
public class OverrideSiblingDerived : OverrideSiblingBase
{
	public override string? Tuning { get; set; }
}

/// <summary>A decorated type reached below collections, for error-location tests.</summary>
public class ErrorLocationSibling
{
	public int Mode { get; set; }

	[JsonRequiredIfSiblingIs(nameof(Mode), 1)]
	public string? Tuning { get; set; }
}

/// <summary>A claimed type whose only decorated member lives one level down.</summary>
public class ErrorLocationOuter
{
	[System.Text.Json.Serialization.JsonPropertyName("x")]
	public ErrorLocationSibling? X { get; set; }
}

/// <summary>Reads <see cref="SimpleConfig"/> from a compact shape, <c>{"k":...,"t":...}</c>, unlike its own contract.</summary>
public sealed class CompactSimpleConfigConverter : JsonConverter<SimpleConfig>
{
	public override SimpleConfig Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
	{
		using JsonDocument document = JsonDocument.ParseValue(ref reader);
		JsonElement root = document.RootElement;

		return new SimpleConfig
		{
			Kind = Enum.Parse<Kind>(root.GetProperty("k").GetString()!),
			Tuning = root.TryGetProperty("t", out JsonElement tuning) ? tuning.GetString() : null,
		};
	}

	public override void Write(Utf8JsonWriter writer, SimpleConfig value, JsonSerializerOptions options)
	{
		ArgumentNullException.ThrowIfNull(writer);
		ArgumentNullException.ThrowIfNull(value);

		writer.WriteStartObject();
		writer.WriteString("k", value.Kind.ToString());
		writer.WriteString("t", value.Tuning);
		writer.WriteEndObject();
	}
}

/// <summary>Reads a list of <see cref="SimpleConfig"/> through <see cref="CompactSimpleConfigConverter"/>.</summary>
public sealed class CompactSimpleConfigListConverter : JsonConverter<List<SimpleConfig>>
{
	private static readonly CompactSimpleConfigConverter Element = new();

	public override List<SimpleConfig> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
	{
		List<SimpleConfig> items = [];

		while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
		{
			items.Add(Element.Read(ref reader, typeof(SimpleConfig), options));
		}

		return items;
	}

	public override void Write(Utf8JsonWriter writer, List<SimpleConfig> value, JsonSerializerOptions options)
	{
		ArgumentNullException.ThrowIfNull(writer);
		ArgumentNullException.ThrowIfNull(value);

		writer.WriteStartArray();
		foreach (SimpleConfig item in value)
		{
			Element.Write(writer, item, options);
		}

		writer.WriteEndArray();
	}
}

/// <summary>A decorated type reached only through a property-level converter with a different JSON shape.</summary>
public sealed class PropertyConverterHolder
{
	[JsonConverter(typeof(CompactSimpleConfigConverter))]
	public SimpleConfig? Child { get; set; }
}

/// <summary>A list of a decorated type behind a property-level converter with a different JSON shape.</summary>
public sealed class PropertyConverterListHolder
{
	[JsonConverter(typeof(CompactSimpleConfigListConverter))]
	[SuppressMessage("Design", "CA1002:Do not expose generic lists", Justification = "Test fixture round-trips through JSON deserialization, which requires a settable collection property.")]
	[SuppressMessage("Usage", "CA2227:Collection properties should be read only", Justification = "Test fixture round-trips through JSON deserialization, which requires a settable collection property.")]
	public List<SimpleConfig>? Children { get; set; }
}

/// <summary>A converter-bound member next to a plainly reached decorated one, which must still be validated.</summary>
public sealed class PropertyConverterMixedHolder
{
	[JsonConverter(typeof(CompactSimpleConfigConverter))]
	public SimpleConfig? Compact { get; set; }

	public SimpleConfig? Plain { get; set; }
}

/// <summary>A decorated child whose default instance would violate its own rule.</summary>
public sealed class AdvancedByDefaultConfig
{
	public Kind Kind { get; set; } = Kind.Advanced;

	[JsonRequiredIfSiblingIs(nameof(Kind), Kind.Advanced)]
	public string? Tuning { get; set; }
}

/// <summary>Binds its get-only <see cref="Child"/> through its own public constructor.</summary>
public class PublicCtorBoundBase(AdvancedByDefaultConfig child)
{
	public AdvancedByDefaultConfig Child { get; } = child;
}

/// <summary>Uses a parameterless constructor, so System.Text.Json never binds the base's get-only <c>Child</c>.</summary>
public sealed class ParameterlessCtorDerived : PublicCtorBoundBase
{
	public ParameterlessCtorDerived()
		: base(new AdvancedByDefaultConfig())
	{
	}

	public string? Name { get; set; }
}

/// <summary>Binds its get-only <see cref="Child"/> only through a protected constructor.</summary>
public class ProtectedCtorBoundBase
{
	protected ProtectedCtorBoundBase(AdvancedByDefaultConfig child) => Child = child;

	public AdvancedByDefaultConfig Child { get; }
}

/// <summary>Binds the base's get-only <c>Child</c> through its own public constructor.</summary>
public sealed class BindingCtorDerived(AdvancedByDefaultConfig child) : ProtectedCtorBoundBase(child);

/// <summary>An <c>object</c> sibling compared against a string constant it will never equal at runtime.</summary>
public sealed class ObjectStringSiblingConfig
{
	public object? Mode { get; set; }

	[JsonRequiredIfSiblingIs(nameof(Mode), "Advanced")]
	public int? Tuning { get; set; }
}

/// <summary>An <c>object</c> sibling compared against a numeric constant it will never equal at runtime.</summary>
public sealed class ObjectNumberSiblingConfig
{
	public object? Level { get; set; }

	[JsonRequiredIfSiblingIs(nameof(Level), 3)]
	public int? Tuning { get; set; }
}

/// <summary>A <see cref="System.Text.Json.JsonElement"/> sibling compared against a string constant.</summary>
public sealed class JsonElementSiblingConfig
{
	public System.Text.Json.JsonElement Mode { get; set; }

	[JsonRequiredIfSiblingIs(nameof(Mode), "Advanced")]
	public int? Tuning { get; set; }
}

/// <summary>A <see cref="System.Text.Json.Nodes.JsonNode"/> sibling compared against a string constant.</summary>
public sealed class JsonNodeSiblingConfig
{
	public System.Text.Json.Nodes.JsonNode? Mode { get; set; }

	[JsonRequiredIfSiblingIs(nameof(Mode), "Advanced")]
	public int? Tuning { get; set; }
}

/// <summary>An array sibling compared against an array constant, which it never equals by reference.</summary>
public sealed class ArraySiblingConfig
{
	[SuppressMessage("Performance", "CA1819:Properties should not return arrays", Justification = "The array-typed sibling is the case under test.")]
	public int[]? Codes { get; set; }

	[JsonRequiredIfSiblingIs(nameof(Codes), new[] { 1, 2 })]
	public string? Tuning { get; set; }
}

/// <summary>An <see cref="IEnumerable{T}"/> sibling compared against an array constant.</summary>
public sealed class EnumerableSiblingConfig
{
	public IEnumerable<int>? Codes { get; set; }

	[JsonRequiredIfSiblingIs(nameof(Codes), new[] { 1, 2 })]
	public string? Tuning { get; set; }
}

/// <summary>A non-nullable <c>int</c> sibling compared against <c>null</c>, which it can never hold.</summary>
public sealed class IntNullSiblingConfig
{
	public int Count { get; set; }

	[JsonRequiredIfSiblingIs(nameof(Count), null)]
	public string? Tuning { get; set; }
}

/// <summary>A non-nullable enum sibling compared against <c>null</c>, which it can never hold.</summary>
public sealed class EnumNullSiblingConfig
{
	public Kind Kind { get; set; }

	[JsonRequiredIfSiblingIs(nameof(Kind), null)]
	public string? Tuning { get; set; }
}

/// <summary>A non-nullable <see cref="Guid"/> sibling compared against <c>null</c>, which it can never hold.</summary>
public sealed class GuidNullSiblingConfig
{
	public Guid Id { get; set; }

	[JsonRequiredIfSiblingIs(nameof(Id), null)]
	public string? Tuning { get; set; }
}

/// <summary>A nullable <c>int</c> sibling compared against <c>null</c>, which an absent or null sibling does equal.</summary>
public sealed class NullableIntNullSiblingConfig
{
	public int? Count { get; set; }

	[JsonRequiredIfSiblingIs(nameof(Count), null)]
	public string? Tuning { get; set; }
}

/// <summary>An <c>object</c> sibling compared against <c>null</c>, which a null sibling does equal.</summary>
public sealed class ObjectNullSiblingConfig
{
	public object? Mode { get; set; }

	[JsonRequiredIfSiblingIs(nameof(Mode), null)]
	public int? Tuning { get; set; }
}

/// <summary>A base class whose rule names its own private, <c>[JsonInclude]</c>d sibling property.</summary>
public class PrivateSiblingPropertyBase
{
	[JsonInclude]
	private Kind Kind { get; set; }

	[JsonRequiredIfSiblingIs(nameof(Kind), Kind.Advanced)]
	public string? Tuning { get; set; }
}

/// <summary>Inherits a rule whose sibling is a private property of the base class.</summary>
public sealed class PrivateSiblingPropertyDerived : PrivateSiblingPropertyBase
{
	public string? Extra { get; set; }
}

/// <summary>A base class whose rule names its own private field, set only through its constructor.</summary>
public class PrivateSiblingFieldBase
{
	private readonly Kind kind;

	public PrivateSiblingFieldBase()
		: this(Kind.Basic)
	{
	}

	protected PrivateSiblingFieldBase(Kind kind) => this.kind = kind;

	[JsonRequiredIfSiblingIs(nameof(kind), Kind.Advanced)]
	public string? Tuning { get; set; }
}

/// <summary>Inherits a rule whose sibling is a private field of the base class, left at its default.</summary>
public sealed class PrivateSiblingFieldBasicDerived : PrivateSiblingFieldBase
{
	public string? Extra { get; set; }
}

/// <summary>Inherits a rule whose sibling is a private field of the base class, set to satisfy the condition.</summary>
public sealed class PrivateSiblingFieldAdvancedDerived : PrivateSiblingFieldBase
{
	public PrivateSiblingFieldAdvancedDerived()
		: base(Kind.Advanced)
	{
	}
}

/// <summary>
/// Holds two decorated children in public fields and nothing decorated of its own, so it is only
/// claimed when reachability looks through fields.
/// </summary>
public sealed class TwoFieldHolder
{
	[SuppressMessage("Design", "CA1051:Do not declare visible instance fields", Justification = "Test fixture exercises reachability through public fields under IncludeFields = true, which requires actual fields.")]
	public SimpleConfig? A;

	[SuppressMessage("Design", "CA1051:Do not declare visible instance fields", Justification = "Test fixture exercises reachability through public fields under IncludeFields = true, which requires actual fields.")]
	public SimpleConfig? B;
}

/// <summary>The property-shaped twin of <see cref="TwoFieldHolder"/>.</summary>
public sealed class TwoPropertyHolder
{
	public SimpleConfig? A { get; set; }

	public SimpleConfig? B { get; set; }
}

/// <summary>A decorated type that can point back at itself, for cycle handling on write.</summary>
public sealed class CyclicDecoratedConfig
{
	public Kind Kind { get; set; }

	[JsonRequiredIfSiblingIs(nameof(Kind), Kind.Advanced)]
	public string? Tuning { get; set; }

	public CyclicDecoratedConfig? Next { get; set; }
}

/// <summary>A decorated type that registers the factory through a type-level attribute, which is not supported.</summary>
[JsonConverter(typeof(JsonRequiredConditionallyConverterFactory))]
public sealed class AttributeRegisteredConfig
{
	public Kind Kind { get; set; }

	[JsonRequiredIfSiblingIs(nameof(Kind), Kind.Advanced)]
	public string? Tuning { get; set; }
}

/// <summary>Holds an <see cref="AttributeRegisteredConfig"/>, so the attribute is reached through a member.</summary>
public sealed class AttributeRegisteredHolder
{
	public AttributeRegisteredConfig? Child { get; set; }
}

/// <summary>A dictionary key whose converter fails in a way that is not a rejected name.</summary>
public readonly record struct FaultingKey(int Value);

/// <summary>
/// Reads and writes <see cref="FaultingKey"/> as a number, but throws an exception that is not a
/// parse failure when asked for a property name, so the failure must not be taken as one.
/// </summary>
public sealed class FaultingKeyConverter : JsonConverter<FaultingKey>
{
	public override FaultingKey Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
		new(reader.GetInt32());

	public override void Write(Utf8JsonWriter writer, FaultingKey value, JsonSerializerOptions options)
	{
		ArgumentNullException.ThrowIfNull(writer);
		writer.WriteNumberValue(value.Value);
	}

	public override FaultingKey ReadAsPropertyName(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
		throw new KeyNotFoundException("The key converter's own lookup failed.");
}

/// <summary>
/// An immutable holder whose only constructor is a private <c>[JsonConstructor]</c>, which
/// System.Text.Json 8.0 and later honours.
/// </summary>
public sealed class PrivateConstructorHolder
{
	[SuppressMessage("CodeQuality", "IDE0051:Remove unused private members", Justification = "System.Text.Json calls this constructor through [JsonConstructor]; being private is what the fixture exists to reproduce.")]
	[JsonConstructor]
	private PrivateConstructorHolder(SimpleConfig child) => Child = child;

	public SimpleConfig Child { get; }
}

/// <summary>The two-member, internal-constructor twin of <see cref="PrivateConstructorHolder"/>.</summary>
public sealed class InternalConstructorHolder
{
	[JsonConstructor]
	internal InternalConstructorHolder(SimpleConfig a, SimpleConfig b)
	{
		A = a;
		B = b;
	}

	public SimpleConfig A { get; }

	public SimpleConfig B { get; }
}

/// <summary>The value-type twin of <see cref="PrivateConstructorHolder"/>.</summary>
[SuppressMessage("Performance", "CA1815:Override equals and operator equals on value types", Justification = "Test fixture is never compared for equality; adding members would obscure the exact struct shape the fixture exists to reproduce.")]
public readonly struct PrivateConstructorStructHolder
{
	[SuppressMessage("CodeQuality", "IDE0051:Remove unused private members", Justification = "System.Text.Json calls this constructor through [JsonConstructor]; being private is what the fixture exists to reproduce.")]
	[JsonConstructor]
	private PrivateConstructorStructHolder(SimpleConfig child) => Child = child;

	public SimpleConfig Child { get; }
}

/// <summary>A probe System.Text.Json 8.0+ can construct only by honouring a private <c>[JsonConstructor]</c>.</summary>
public sealed class HonouredConstructorProbe
{
	[SuppressMessage("CodeQuality", "IDE0051:Remove unused private members", Justification = "System.Text.Json calls this constructor through [JsonConstructor]; being private is what the fixture exists to reproduce.")]
	[JsonConstructor]
	private HonouredConstructorProbe(int value) => Value = value;

	public int Value { get; }
}

/// <summary>A probe with no constructor System.Text.Json may use, so it is refused outright.</summary>
public sealed class UnconstructibleProbe
{
	[SuppressMessage("CodeQuality", "IDE0051:Remove unused private members", Justification = "The fixture needs a constructor System.Text.Json may not use; being private and unannotated is the point.")]
	private UnconstructibleProbe(int value) => Value = value;

	public int Value { get; }
}

/// <summary>A probe whose two <c>[JsonConstructor]</c> candidates make the choice ambiguous.</summary>
public sealed class AmbiguousConstructorProbe
{
	[JsonConstructor]
	public AmbiguousConstructorProbe() { }

	[SuppressMessage("CodeQuality", "IDE0051:Remove unused private members", Justification = "System.Text.Json sees this constructor through [JsonConstructor]; a second annotated constructor is what the fixture exists to reproduce.")]
	[JsonConstructor]
	private AmbiguousConstructorProbe(int value) => Value = value;

	public int Value { get; }
}

/// <summary>An enum sibling compared against a numeric string, which is not a member's name.</summary>
public sealed class NumericStringEnumSiblingConfig
{
	public Kind Kind { get; set; }

	[JsonRequiredIfSiblingIs(nameof(Kind), "1")]
	public string? Tuning { get; set; }
}

/// <summary>
/// A dictionary that implements only the generic <see cref="IDictionary{TKey, TValue}"/>, not the
/// non-generic <see cref="System.Collections.IDictionary"/>.
/// </summary>
/// <typeparam name="TKey">The key type.</typeparam>
/// <typeparam name="TValue">The value type.</typeparam>
[SuppressMessage("Naming", "CA1711:Identifiers should not have incorrect suffix", Justification = "The fixture is a dictionary.")]
public sealed class GenericOnlyDictionary<TKey, TValue> : IDictionary<TKey, TValue>
	where TKey : notnull
{
	private readonly Dictionary<TKey, TValue> inner = [];

	public TValue this[TKey key] { get => inner[key]; set => inner[key] = value; }

	public ICollection<TKey> Keys => inner.Keys;

	public ICollection<TValue> Values => inner.Values;

	public int Count => inner.Count;

	public bool IsReadOnly => false;

	public void Add(TKey key, TValue value) => inner.Add(key, value);

	public void Add(KeyValuePair<TKey, TValue> item) => inner.Add(item.Key, item.Value);

	public void Clear() => inner.Clear();

	public bool Contains(KeyValuePair<TKey, TValue> item) => ((ICollection<KeyValuePair<TKey, TValue>>)inner).Contains(item);

	public bool ContainsKey(TKey key) => inner.ContainsKey(key);

	public void CopyTo(KeyValuePair<TKey, TValue>[] array, int arrayIndex) => ((ICollection<KeyValuePair<TKey, TValue>>)inner).CopyTo(array, arrayIndex);

	public IEnumerator<KeyValuePair<TKey, TValue>> GetEnumerator() => inner.GetEnumerator();

	public bool Remove(TKey key) => inner.Remove(key);

	public bool Remove(KeyValuePair<TKey, TValue> item) => ((ICollection<KeyValuePair<TKey, TValue>>)inner).Remove(item);

	public bool TryGetValue(TKey key, [MaybeNullWhen(false)] out TValue value) => inner.TryGetValue(key, out value);

	System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
}

/// <summary>Holds decorated children behind a string-keyed generic-only dictionary.</summary>
public sealed class GenericOnlyDictionaryHolder
{
	[SuppressMessage("Usage", "CA2227:Collection properties should be read only", Justification = "Test fixture round-trips through JSON deserialization, which requires a settable collection property.")]
	public GenericOnlyDictionary<string, SimpleConfig> Items { get; set; } = [];
}

/// <summary>Holds decorated children behind an int-keyed generic-only dictionary.</summary>
public sealed class IntKeyedGenericOnlyDictionaryHolder
{
	[SuppressMessage("Usage", "CA2227:Collection properties should be read only", Justification = "Test fixture round-trips through JSON deserialization, which requires a settable collection property.")]
	public GenericOnlyDictionary<int, SimpleConfig> Items { get; set; } = [];
}

/// <summary>An enum whose only nonzero member is negative, so no byte-backed enum can hold it.</summary>
public enum NegativeOnly
{
	None = 0,
	Minus = -1,
}

/// <summary>A byte-backed enum.</summary>
[SuppressMessage("Design", "CA1028:Enum Storage should be Int32", Justification = "The underlying type is what the test is about.")]
public enum ByteBacked : byte
{
	None = 0,
	One = 1,
	Max = 255,
}

/// <summary>A long-backed enum whose member is beyond the range of an int.</summary>
[SuppressMessage("Design", "CA1028:Enum Storage should be Int32", Justification = "The underlying type is what the test is about.")]
public enum WideOnly : long
{
	None = 0,
	Big = (1L << 40) + 3,
}

/// <summary>A small enum whose member every integer-backed enum can hold.</summary>
public enum SmallOnly
{
	None = 0,
	One = 1,
}

/// <summary>A byte-backed enum sibling compared against a different enum's negative member.</summary>
public sealed class CrossEnumNegativeConfig
{
	public ByteBacked K { get; set; }

	[JsonRequiredIfSiblingIs(nameof(K), NegativeOnly.Minus)]
	public string? T { get; set; }
}

/// <summary>An int-backed enum sibling compared against a different enum's member beyond int's range.</summary>
public sealed class CrossEnumWideConfig
{
	public Kind K { get; set; }

	[JsonRequiredIfSiblingIs(nameof(K), WideOnly.Big)]
	public string? T { get; set; }
}

/// <summary>A byte-backed enum sibling compared against a different enum's in-range member.</summary>
public sealed class CrossEnumInRangeConfig
{
	public ByteBacked K { get; set; }

	[JsonRequiredIfSiblingIs(nameof(K), SmallOnly.One)]
	public string? T { get; set; }
}

/// <summary>An <see cref="Int128"/> sibling matched by an <c>int</c> attribute argument (#124).</summary>
public sealed class Int128SiblingConfig
{
	public Int128 Big { get; set; }

	[JsonRequiredIfSiblingIs(nameof(Big), 1)]
	public string? Tuning { get; set; }
}

/// <summary>An <see cref="Int128"/> sibling matched by a <c>long</c> constant beyond the <c>int</c> range.</summary>
public sealed class Int128LongSiblingConfig
{
	public Int128 Big { get; set; }

	[JsonRequiredIfSiblingIs(nameof(Big), long.MinValue)]
	public string? Tuning { get; set; }
}

/// <summary>A <see cref="UInt128"/> sibling matched by an <c>int</c> attribute argument (#124).</summary>
public sealed class UInt128SiblingConfig
{
	public UInt128 U { get; set; }

	[JsonRequiredIfSiblingIs(nameof(U), 1)]
	public string? Tuning { get; set; }
}

/// <summary>A <see cref="UInt128"/> sibling compared against a negative constant, which it can never hold.</summary>
public sealed class NegativeConstantUInt128SiblingConfig
{
	public UInt128 U { get; set; }

	[JsonRequiredIfSiblingIs(nameof(U), -1)]
	public string? Tuning { get; set; }
}

/// <summary>An <see cref="Int128"/> sibling compared against a fractional constant, which it can never hold.</summary>
public sealed class FractionalConstantInt128SiblingConfig
{
	public Int128 Big { get; set; }

	[JsonRequiredIfSiblingIs(nameof(Big), 2.5)]
	public string? Tuning { get; set; }
}

/// <summary>A <see cref="Half"/> sibling matched by a <c>double</c> attribute argument (#124).</summary>
public sealed class HalfSiblingConfig
{
	public Half H { get; set; }

	[JsonRequiredIfSiblingIs(nameof(H), 1.0)]
	public string? Tuning { get; set; }
}

/// <summary>A <see cref="Half"/> sibling compared against a <c>double</c> constant no Half equals exactly.</summary>
public sealed class InexactDoubleConstantHalfSiblingConfig
{
	public Half H { get; set; }

	[JsonRequiredIfSiblingIs(nameof(H), 0.1)]
	public string? Tuning { get; set; }
}

/// <summary>A <see cref="Half"/> sibling compared against a constant beyond its range.</summary>
public sealed class OutOfRangeConstantHalfSiblingConfig
{
	public Half H { get; set; }

	[JsonRequiredIfSiblingIs(nameof(H), 100000)]
	public string? Tuning { get; set; }
}

/// <summary>A <see cref="Half"/> sibling compared against an integer constant it rounds away (2049 becomes 2048).</summary>
public sealed class InexactIntegerConstantHalfSiblingConfig
{
	public Half H { get; set; }

	[JsonRequiredIfSiblingIs(nameof(H), 2049)]
	public string? Tuning { get; set; }
}

/// <summary>A decorated type with a free-form string dictionary beside its rule (#58).</summary>
public sealed class TaggedConfig
{
	public Kind Kind { get; set; }

	[JsonRequiredIfSiblingIs(nameof(Kind), Kind.Advanced)]
	public string? Tuning { get; set; }

	[SuppressMessage("Usage", "CA2227:Collection properties should be read only", Justification = "Test fixture round-trips through JSON deserialization, which requires a settable collection property.")]
	public Dictionary<string, string>? Tags { get; set; }
}
