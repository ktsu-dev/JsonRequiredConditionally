// Copyright (c) 2023-2026 ktsu-dev contributors

namespace ktsu.JsonRequiredConditionally;

using System.Collections;
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

/// <summary>
/// Builds the requirement rules for a type by reflecting over its decorated members.
/// </summary>
internal static class RequirementRuleCompiler
{
	private const BindingFlags SiblingFlags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;

	private static readonly ConcurrentDictionary<Type, bool> EligibilityCache = new();

	private static readonly ConcurrentDictionary<Type, bool> PolymorphismCache = new();

	[SuppressMessage("Style", "IDE0028:Collection initialization can be simplified", Justification = "A collection expression does not compile for ConditionalWeakTable on netstandard2.0.")]
	private static readonly ConditionalWeakTable<JsonSerializerOptions, ConcurrentDictionary<Type, RequirementRule[]>> RuleCache = new();

	[SuppressMessage("Style", "IDE0028:Collection initialization can be simplified", Justification = "A collection expression does not compile for ConditionalWeakTable on netstandard2.0.")]
	private static readonly ConditionalWeakTable<JsonSerializerOptions, ConcurrentDictionary<Type, NonEmptyRule[]>> NonEmptyRuleCache = new();

	/// <summary>
	/// A reflection-based options instance used only to ask System.Text.Json's own contract model
	/// which members of a type it would actually serialize, for the purpose of deciding whether a
	/// type carries or transitively reaches a decorated member. This is deliberately not derived
	/// from any caller's options -- <see cref="JsonConverterFactory"/>'s
	/// <c>CanConvert</c> is only ever given a <see cref="Type"/>, so no caller options exist yet to
	/// consult at this point; see the remarks on <see cref="HasRules"/>. It includes fields, used
	/// by <see cref="HasDirectlyDecoratedMember"/> and <see cref="EnumerateReachableMemberTypes"/>.
	/// </summary>
	/// <remarks>
	/// <see cref="JsonRequiredIfSiblingIsAttribute"/> declares <see cref="AttributeTargets.Field"/>,
	/// so a type whose only decorated member is a plain public field must still be claimed --
	/// otherwise a caller with <c>IncludeFields = true</c> silently gets no enforcement at all.
	/// Claiming such a type is safe in both directions: when the caller does include fields, rule
	/// compilation runs against their real options and produces the rule; when they do not, the
	/// field is absent from <see cref="JsonTypeInfo.Properties"/>, so no rule is produced and the
	/// only cost is buffering a type that turns out to have nothing to validate. There is no false
	/// positive either way, because System.Text.Json does not populate the field in that
	/// configuration either.
	/// <para>
	/// Reachability probes the same way, for the same reason. The walk runs under the caller's own
	/// options, so with <c>IncludeFields = true</c> it descends into fields; a holder reached only
	/// through fields must therefore be claimed, or each decorated child validates on its own and
	/// loses its path and every violation after the first. With <c>IncludeFields = false</c> the
	/// holder is claimed for nothing: System.Text.Json does not populate the fields and the walk
	/// does not see them, so the only cost is buffering.
	/// </para>
	/// </remarks>
	private static readonly JsonSerializerOptions FieldAwareProbeOptions =
		new() { TypeInfoResolver = new DefaultJsonTypeInfoResolver(), IncludeFields = true };

	/// <summary>
	/// Determines whether a type carries at least one decorated member, or transitively reaches a
	/// type that does through its own members' object graph, and is itself shaped like an object, or is
	/// a list or dictionary whose elements or values reach one.
	/// </summary>
	/// <param name="type">The candidate type.</param>
	/// <returns>True when the type should be routed through the converter.</returns>
	/// <remarks>
	/// Transitivity matters: a container with no decorated member of its own (e.g. one holding a
	/// <c>List&lt;T&gt;</c> of a decorated <c>T</c>) must still be claimed at its own top, or its
	/// decorated descendants get independently re-resolved by System.Text.Json using the caller's
	/// original options instead of being reached by this type's own graph walk — each losing all
	/// path context above itself.
	/// <para>
	/// <see cref="JsonConverterFactory"/>'s <c>CanConvert</c> receives
	/// only a <see cref="Type"/>, never the caller's <see cref="JsonSerializerOptions"/>, so this
	/// reachability check cannot honour caller-specific settings such as <c>IncludeFields</c> or a
	/// custom naming policy. It uses <see cref="FieldAwareProbeOptions"/> -- a fixed,
	/// reflection-based, default-configured instance that includes fields -- as the best available
	/// approximation of "what would System.Text.Json actually walk into". This is an inherent limitation of the
	/// claiming API, not something any implementation strategy here could fully avoid.
	/// </para>
	/// </remarks>
	internal static bool HasRules(Type type)
	{
		if (EligibilityCache.TryGetValue(type, out bool cached))
		{
			return cached;
		}

		// Polymorphism is checked first: a [JsonDerivedType] collection is pairable too, but claiming it
		// breaks its $type/$values metadata on both read and write (#114), as for any polymorphic type.
		if (ParticipatesInPolymorphism(type))
		{
			EligibilityCache.TryAdd(type, false);
			return false;
		}

		if (IsPairableCollection(type))
		{
			bool reaches = CollectionReachesRules(type, []);
			EligibilityCache.TryAdd(type, reaches);
			return reaches;
		}

		if (IsExcludedFromEligibility(type))
		{
			EligibilityCache.TryAdd(type, false);
			return false;
		}

		HashSet<Type> visited = [];
		List<Type> reachable = [];

		if (CollectReachable(type, visited, reachable))
		{
			// A decorated type was found somewhere in the reachable graph. `type` is definitely
			// eligible; other, not-yet-fully-explored nodes on the way are left uncached here and
			// resolved independently (cheaply, since they benefit from whatever got cached during
			// this pass) whenever they are queried directly.
			EligibilityCache.TryAdd(type, true);
			return true;
		}

		// The entire reachable component was explored -- each type visited at most once, via
		// `visited` -- with no decoration found anywhere. Reachability is transitive: whatever any
		// type in `reachable` can itself reach is a subset of what `type` reaches, so if nothing in
		// the whole component is decorated, none of them are eligible either. Caching the whole
		// component in one pass here is what keeps a densely-connected type graph (e.g. many
		// mutually-referencing undecorated types) from being independently rediscovered, node by
		// node, on every later call -- without it, resolving eligibility for a type graph shaped
		// like a clique degrades to enumerating simple paths, which is factorial in the number of
		// types.
		foreach (Type visitedType in reachable)
		{
			EligibilityCache.TryAdd(visitedType, false);
		}

		return false;
	}

	/// <summary>
	/// Collects every type reachable from <paramref name="type"/>, visiting each at most once, and
	/// reports whether a directly-decorated type was found anywhere in the reachable graph.
	/// </summary>
	/// <param name="type">The type to explore from.</param>
	/// <param name="visited">
	/// Types already visited in this traversal. Doubles as cycle protection: a type is added before
	/// its own members are explored, so a cyclic reference back to it is a no-op rather than
	/// infinite recursion.
	/// </param>
	/// <param name="reachable">Accumulates every non-excluded type visited, in visitation order.</param>
	/// <returns>True as soon as a directly-decorated type is found anywhere in the reachable graph.</returns>
	private static bool CollectReachable(Type type, HashSet<Type> visited, List<Type> reachable)
	{
		if (IsExcludedFromEligibility(type) || !visited.Add(type))
		{
			return false;
		}

		if (EligibilityCache.TryGetValue(type, out bool cached))
		{
			// Already resolved by an earlier call: trust it rather than re-exploring. A cached
			// `false` specifically means this type's entire reachable set was already proven, in
			// full, to be decoration-free.
			return cached;
		}

		reachable.Add(type);

		if (HasDirectlyDecoratedMember(type))
		{
			return true;
		}

		foreach (Type memberType in EnumerateReachableMemberTypes(type))
		{
			if (CollectReachable(memberType, visited, reachable))
			{
				return true;
			}
		}

		return false;
	}

	/// <summary>
	/// Determines whether a type is a collection <see cref="GraphValidator"/> can pair with its JSON:
	/// an <see cref="IList"/>, paired by position, or an <see cref="IDictionary"/>, paired by key.
	/// </summary>
	/// <param name="type">The candidate type.</param>
	/// <returns>True for a list, array or dictionary type.</returns>
	/// <remarks>
	/// Other sequences -- sets, stacks, queues, bare <see cref="IEnumerable"/> -- are left out for the
	/// reasons given on <c>GraphValidator.DescendList</c>: claiming one would materialize its elements
	/// factory-free and then not walk them, so they would go unvalidated instead of being validated
	/// one by one. An <see cref="IList"/> that is also a set, such as <c>ImmutableSortedSet&lt;T&gt;</c>,
	/// is still claimed: <c>GraphValidator.Descend</c> pairs it element by element rather than by
	/// position (#115).
	/// </remarks>
	private static bool IsPairableCollection(Type type) =>
		type != typeof(string) && (typeof(IList).IsAssignableFrom(type) || typeof(IDictionary).IsAssignableFrom(type));

	/// <summary>
	/// Determines whether a list or dictionary's element or value type reaches a decorated member,
	/// through any number of nested lists and dictionaries.
	/// </summary>
	/// <param name="type">A type for which <see cref="IsPairableCollection"/> is true.</param>
	/// <param name="visited">Collection types already inspected, so a collection that holds itself ends the search.</param>
	/// <returns>True when the collection should be claimed at its own top.</returns>
	/// <remarks>
	/// Claiming a collection only matters when it is the root of the payload. Below a claimed holder
	/// the subtree is materialized through factory-free options and walked by the holder's own
	/// converter, so nothing there is claimed again. At the root, nothing above the elements is
	/// claimed unless the collection is: System.Text.Json's own collection converter then validates
	/// each element on its own, which reports only the first failing element and with no index or key.
	/// </remarks>
	private static bool CollectionReachesRules(Type type, HashSet<Type> visited)
	{
		if (!visited.Add(type))
		{
			return false;
		}

		foreach (Type immediateElement in EnumerateImmediateElementTypes(type))
		{
			Type element = UnwrapNullable(immediateElement);

			if (IsPairableCollection(element) && !ParticipatesInPolymorphism(element)
				? CollectionReachesRules(element, visited)
				: HasRules(element))
			{
				return true;
			}
		}

		return false;
	}

	private static bool IsExcludedFromEligibility(Type type) =>
		type.IsPrimitive || type.IsEnum || type == typeof(string) || type == typeof(decimal) ||
		typeof(IEnumerable).IsAssignableFrom(type) || ParticipatesInPolymorphism(type);

	/// <summary>
	/// Determines whether a type takes part in a System.Text.Json polymorphic hierarchy, either by
	/// carrying <c>[JsonPolymorphic]</c>/<c>[JsonDerivedType]</c> itself or by deriving from (or
	/// implementing) something that does.
	/// </summary>
	/// <param name="type">The candidate type.</param>
	/// <returns>True when the type participates in a polymorphic hierarchy.</returns>
	/// <remarks>
	/// Such a type must not be claimed. System.Text.Json writes and reads its type discriminator
	/// itself, around the converter for the derived type, and refuses outright
	/// (<see cref="NotSupportedException"/>: "The converter for derived type 'X' does not support
	/// metadata writes or reads") when that converter is a custom one. Claiming the type would
	/// therefore break a working polymorphic model on both read and write merely by registering this
	/// library -- so eligibility refuses rather than throws, and the cost is that conditional
	/// requirements are not enforced inside polymorphic hierarchies.
	/// <para>
	/// Both attributes are declared <c>Inherited = false</c>, so the base chain and the implemented
	/// interfaces have to be walked explicitly rather than relying on <c>Type.IsDefined</c> with
	/// inheritance.
	/// </para>
	/// </remarks>
	private static bool ParticipatesInPolymorphism(Type type) =>
		PolymorphismCache.GetOrAdd(type, static candidate =>
		{
			for (Type? current = candidate; current is not null; current = current.BaseType)
			{
				if (DeclaresPolymorphism(current))
				{
					return true;
				}
			}

			foreach (Type contract in candidate.GetInterfaces())
			{
				if (DeclaresPolymorphism(contract))
				{
					return true;
				}
			}

			return false;
		});

	private static bool DeclaresPolymorphism(Type type) =>
		type.IsDefined(typeof(JsonPolymorphicAttribute), inherit: false) ||
		type.IsDefined(typeof(JsonDerivedTypeAttribute), inherit: false);

	/// <summary>
	/// Compiles the requirement rules for a type against a specific set of serializer options.
	/// </summary>
	/// <param name="type">The type to compile rules for.</param>
	/// <param name="options">
	/// The options to resolve the type's member model through. Must be factory-free (or otherwise
	/// not carrying this library's converter for <paramref name="type"/>) -- System.Text.Json leaves
	/// <see cref="JsonTypeInfo.Properties"/> empty for a type with its own converter, which would
	/// make every claimed type appear to have no members at all.
	/// </param>
	/// <returns>One rule per decorated member.</returns>
	/// <exception cref="InvalidOperationException">A sibling name does not resolve to a readable member.</exception>
	internal static RequirementRule[] Compile(Type type, JsonSerializerOptions options)
	{
		JsonTypeInfo? typeInfo = TryGetTypeInfo(options, type);

		if (typeInfo is null)
		{
			return [];
		}

		List<RequirementRule> rules = [];

		foreach (JsonPropertyInfo property in typeInfo.Properties)
		{
			if (property.AttributeProvider is not MemberInfo member)
			{
				continue;
			}

			JsonRequiredIfSiblingIsAttribute[] attributes =
				[.. member.GetCustomAttributes<JsonRequiredIfSiblingIsAttribute>(inherit: true)];

			if (attributes.Length == 0)
			{
				continue;
			}

			EnsureWrittenByDeserialization(typeInfo, property, member, nameof(JsonRequiredIfSiblingIsAttribute));

			SiblingCondition[] conditions = BuildConditions(type, member.Name, attributes);

			// property.Name is System.Text.Json's own resolved JSON name: an explicit
			// [JsonPropertyName] already wins over the naming policy, so there is no need to
			// re-derive that here the way ResolveJsonName used to.
			rules.Add(new RequirementRule(property.Name, member.Name, conditions));
		}

		return [.. rules];
	}

	/// <summary>
	/// Gets the cached requirement rules for a type under a given set of options.
	/// </summary>
	/// <param name="type">The type to get rules for.</param>
	/// <param name="options">
	/// The options to resolve the type's member model through -- forwarded directly to
	/// <see cref="Compile"/>, this is the only production route into it. Must be factory-free (or
	/// otherwise not carrying this library's converter for <paramref name="type"/>): System.Text.Json
	/// leaves <see cref="JsonTypeInfo.Properties"/> empty for a type with its own converter, so
	/// passing factory-carrying options here silently yields no rules at all, for every type that
	/// converter claims.
	/// </param>
	/// <returns>One rule per decorated member.</returns>
	internal static RequirementRule[] GetRules(Type type, JsonSerializerOptions options)
	{
		ConcurrentDictionary<Type, RequirementRule[]> perType =
			RuleCache.GetValue(options, static _ => new ConcurrentDictionary<Type, RequirementRule[]>());

		return perType.GetOrAdd(type, t => Compile(t, options));
	}

	/// <summary>
	/// Builds the non-empty rules for a type by reflecting over its members decorated with
	/// <see cref="JsonRequiredAndNotEmptyAttribute"/>.
	/// </summary>
	/// <param name="type">The type to compile rules for.</param>
	/// <param name="options">The options to resolve the type's member model through.</param>
	/// <returns>One rule per decorated member.</returns>
	internal static NonEmptyRule[] CompileNonEmpty(Type type, JsonSerializerOptions options)
	{
		JsonTypeInfo? typeInfo = TryGetTypeInfo(options, type);

		if (typeInfo is null)
		{
			return [];
		}

		List<NonEmptyRule> rules = [];

		foreach (JsonPropertyInfo property in typeInfo.Properties)
		{
			if (property.AttributeProvider is not MemberInfo member)
			{
				continue;
			}

			if (!Attribute.IsDefined(member, typeof(JsonRequiredAndNotEmptyAttribute), inherit: true))
			{
				continue;
			}

			EnsureWrittenByDeserialization(typeInfo, property, member, nameof(JsonRequiredAndNotEmptyAttribute));

			// property.Name is System.Text.Json's own resolved JSON name, so an explicit
			// [JsonPropertyName] has already won over the naming policy.
			rules.Add(new NonEmptyRule(property.Name, member.Name));
		}

		return [.. rules];
	}

	/// <summary>
	/// Gets the cached non-empty rules for a type under a given set of options.
	/// </summary>
	/// <param name="type">The type to get rules for.</param>
	/// <param name="options">
	/// The options to resolve the type's member model through. Must be factory-free, for the same
	/// reason documented on <see cref="GetRules"/>: System.Text.Json leaves
	/// <see cref="JsonTypeInfo.Properties"/> empty for a type carrying its own converter, so
	/// factory-carrying options silently yield no rules at all.
	/// </param>
	/// <returns>One rule per decorated member.</returns>
	internal static NonEmptyRule[] GetNonEmptyRules(Type type, JsonSerializerOptions options)
	{
		ConcurrentDictionary<Type, NonEmptyRule[]> perType =
			NonEmptyRuleCache.GetValue(options, static _ => new ConcurrentDictionary<Type, NonEmptyRule[]>());

		return perType.GetOrAdd(type, t => CompileNonEmpty(t, options));
	}

	private static SiblingCondition[] BuildConditions(Type type, string memberName, JsonRequiredIfSiblingIsAttribute[] attributes)
	{
		List<SiblingCondition> conditions = [];

		foreach (IGrouping<string, JsonRequiredIfSiblingIsAttribute> group in
			attributes.GroupBy(attribute => attribute.SiblingName, StringComparer.Ordinal))
		{
			Func<object, object?> accessor = CreateAccessor(type, group.Key, out Type siblingType);
			object?[] values = [.. group.Select(attribute => attribute.Value)];

			foreach (object? value in values)
			{
				EnsureValueCanEverMatch(type, memberName, group.Key, siblingType, value);
			}

			conditions.Add(new SiblingCondition(group.Key, accessor, values));
		}

		return [.. conditions];
	}

	/// <summary>
	/// Rejects an attribute value that could never equal any value of the sibling's declared type.
	/// </summary>
	/// <param name="type">The type carrying the decorated member.</param>
	/// <param name="memberName">The CLR name of the decorated member.</param>
	/// <param name="siblingName">The CLR name of the sibling being compared.</param>
	/// <param name="siblingType">The sibling's declared type.</param>
	/// <param name="value">The constant supplied to the attribute.</param>
	/// <exception cref="InvalidOperationException">The value could never match.</exception>
	/// <remarks>
	/// A rule whose condition can never hold is a coding error, and it fails in the dangerous
	/// direction: the decorated member is simply never required, with nothing to notice. This mirrors
	/// how an unresolvable sibling <em>name</em> already behaves.
	/// </remarks>
	private static void EnsureValueCanEverMatch(Type type, string memberName, string siblingName, Type siblingType, object? value)
	{
		if (ValueMatcher.CanEverMatch(siblingType, value))
		{
			return;
		}

		string described = value switch
		{
			null => "null",
			string text => $"\"{text}\"",
			_ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty,
		};

		string reason = value is null
			? $" A non-nullable value type is never null, so declare the sibling as '{siblingType.Name}?' to match an absent or null value."
			: value is Array
			? " Array and other collection constants are not supported: a sibling is compared by equality, which for a collection is reference equality, so declare the sibling with a scalar type such as string, a number or an enum."
			: ValueMatcher.IsOpaqueSiblingType(Nullable.GetUnderlyingType(siblingType) ?? siblingType)
				? " System.Text.Json materializes such a sibling as an uninterpreted JSON value, so declare it with a concrete type such as string, a number or an enum."
				: string.Empty;

		throw new InvalidOperationException(
			$"[{nameof(JsonRequiredIfSiblingIsAttribute)}] on member '{memberName}' of type '{type.Name}' compares sibling '{siblingName}' against {described}, which can never equal a value of the sibling's type '{siblingType.Name}'.{reason}");
	}

	/// <summary>
	/// Refuses a decorated member that System.Text.Json never writes during deserialization.
	/// </summary>
	/// <param name="typeInfo">The contract of the type being deserialized.</param>
	/// <param name="property">The decorated member's contract.</param>
	/// <param name="member">The decorated member.</param>
	/// <param name="attributeName">The name of the attribute decorating it, for the message.</param>
	/// <exception cref="InvalidOperationException">The member is never written by deserialization.</exception>
	/// <remarks>
	/// System.Text.Json discards the payload's value for a get-only member that is neither
	/// constructor-bound nor populated in place, most often a get-only collection. Validating it
	/// would pass or fail on JSON the caller never receives: <c>{"Tags":["a"]}</c> satisfied a
	/// non-empty rule and then arrived as an empty list (#132). A rule that can never be honoured is
	/// a coding error, so it fails loudly here, as an unresolvable or never-matching sibling does.
	/// A set-only member is written, so it passes even though it cannot be read back.
	/// </remarks>
	private static void EnsureWrittenByDeserialization(JsonTypeInfo typeInfo, JsonPropertyInfo property, MemberInfo member, string attributeName)
	{
		if (property.Set is not null || IsPopulatedByDeserialization(typeInfo, property))
		{
			return;
		}

		throw new InvalidOperationException(
			$"[{attributeName}] on member '{member.Name}' of type '{typeInfo.Type.Name}' can never be enforced: System.Text.Json does not write that member during deserialization, so the payload's value for it is discarded. Give it a setter or 'init' accessor, or bind it through the deserialization constructor.");
	}

	private static Func<object, object?> CreateAccessor(Type type, string siblingName, out Type siblingType)
	{
		PropertyInfo? property = FindProperty(type, siblingName);
		if (property is not null && property.CanRead)
		{
			siblingType = property.PropertyType;
			return instance => property.GetValue(instance);
		}

		FieldInfo? field = FindField(type, siblingName);
		if (field is not null)
		{
			siblingType = field.FieldType;
			return instance => field.GetValue(instance);
		}

		throw new InvalidOperationException(
			$"[{nameof(JsonRequiredIfSiblingIsAttribute)}] on type '{type.Name}' names sibling '{siblingName}', which is not a readable property or field of that type.");
	}

	private static PropertyInfo? FindProperty(Type type, string siblingName)
	{
		PropertyInfo? property;

		try
		{
			property = type.GetProperty(siblingName, SiblingFlags);
		}
		catch (AmbiguousMatchException)
		{
			// A derived type hides a same-named base member; prefer the most-derived one.
			property = type.GetProperty(siblingName, SiblingFlags | BindingFlags.DeclaredOnly);
		}

		return property ?? FindInBaseTypes(type, t => t.GetProperty(siblingName, SiblingFlags | BindingFlags.DeclaredOnly));
	}

	private static FieldInfo? FindField(Type type, string siblingName)
	{
		FieldInfo? field;

		try
		{
			field = type.GetField(siblingName, SiblingFlags);
		}
		catch (AmbiguousMatchException)
		{
			// A derived type hides a same-named base member; prefer the most-derived one.
			field = type.GetField(siblingName, SiblingFlags | BindingFlags.DeclaredOnly);
		}

		return field ?? FindInBaseTypes(type, t => t.GetField(siblingName, SiblingFlags | BindingFlags.DeclaredOnly));
	}

	/// <summary>
	/// Searches the base types of <paramref name="type"/>, nearest first, for a member declared on one
	/// of them.
	/// </summary>
	/// <remarks>
	/// Reflection never returns a base class's <em>private</em> members when queried on a derived
	/// type, so a rule a base class declares against its own private sibling resolved for the base
	/// and threw for every subclass. Walking the chain nearest first keeps "most-derived wins" for a
	/// hidden member.
	/// </remarks>
	private static TMember? FindInBaseTypes<TMember>(Type type, Func<Type, TMember?> findDeclared)
		where TMember : MemberInfo
	{
		for (Type? current = type.BaseType; current is not null; current = current.BaseType)
		{
			TMember? member = findDeclared(current);

			if (member is not null)
			{
				return member;
			}
		}

		return null;
	}

	/// <summary>
	/// Determines whether a type has a member directly decorated with
	/// <see cref="JsonRequiredIfSiblingIsAttribute"/>, using System.Text.Json's own contract model
	/// (via <see cref="FieldAwareProbeOptions"/>) to find the member set rather than re-deriving it
	/// from raw reflection, so that <c>[JsonIgnore]</c>, <c>[JsonInclude]</c> on non-public members
	/// and member hiding are all resolved the same way here as they are during the walk.
	/// </summary>
	/// <param name="type">The type to check.</param>
	/// <returns>True when a member of the type's contract carries the attribute.</returns>
	/// <remarks>
	/// This deliberately does not filter by <see cref="IsPopulatedByDeserialization"/>. Whether the
	/// decorated member is one System.Text.Json would itself populate is irrelevant to whether the
	/// requirement holds: the rule is about the member's <em>presence in the payload</em>, not about
	/// its materialized value, and <see cref="Compile"/> emits a rule regardless. Claiming a type on
	/// the strength of such a member is therefore correct, not merely harmless.
	/// <para>
	/// Two attributes claim a type: <see cref="JsonRequiredIfSiblingIsAttribute"/> and
	/// <see cref="JsonRequiredAndNotEmptyAttribute"/>. Either is sufficient. The probe still runs
	/// with <c>IncludeFields = true</c> so a decorated plain field claims its type, and rule
	/// compilation still runs against the caller's real options, so with <c>IncludeFields = false</c>
	/// no rule of either kind is produced and nothing is enforced.
	/// </para>
	/// </remarks>
	private static bool HasDirectlyDecoratedMember(Type type)
	{
		JsonTypeInfo? typeInfo = TryGetTypeInfo(FieldAwareProbeOptions, type);

		if (typeInfo is null)
		{
			return false;
		}

		foreach (JsonPropertyInfo property in typeInfo.Properties)
		{
			if (property.AttributeProvider is MemberInfo member &&
				(Attribute.IsDefined(member, typeof(JsonRequiredIfSiblingIsAttribute), inherit: true) ||
					Attribute.IsDefined(member, typeof(JsonRequiredAndNotEmptyAttribute), inherit: true)))
			{
				return true;
			}
		}

		return false;
	}

	/// <summary>
	/// Enumerates the types reachable from a type's own members, asking System.Text.Json's own
	/// contract model (via <see cref="FieldAwareProbeOptions"/>) which members it would actually
	/// serialize rather than re-deriving that from raw reflection. Collection and dictionary
	/// members are unwrapped to their element or value type rather than yielding the collection
	/// type itself.
	/// </summary>
	/// <param name="type">The type to enumerate reachable member types for.</param>
	/// <returns>The type of each member System.Text.Json would populate, or its element/value type when the member is a collection.</returns>
	/// <remarks>
	/// This must use the same member model <see cref="GraphValidator"/>'s walk uses (property/field
	/// inclusion, <c>[JsonIgnore]</c>, <c>[JsonInclude]</c>, hiding, <c>IncludeFields</c>), or
	/// eligibility and descent would disagree about what is reachable -- eligibility could claim a
	/// type the walk then never actually finds anything to descend into, or vice versa.
	/// </remarks>
	private static IEnumerable<Type> EnumerateReachableMemberTypes(Type type)
	{
		// System.Text.Json reads a KeyValuePair<,> through a built-in converter, so its contract has no
		// properties, yet the walk descends into its Key and Value (see GraphValidator.DescendKeyValuePair).
		// Without this, a holder reaching a decorated type only through a pair went unclaimed.
		if (IsKeyValuePair(type))
		{
			foreach (Type argument in type.GetGenericArguments())
			{
				foreach (Type reachable in UnwrapMemberType(argument))
				{
					yield return reachable;
				}
			}

			yield break;
		}

		JsonTypeInfo? typeInfo = TryGetTypeInfo(FieldAwareProbeOptions, type);

		if (typeInfo is null)
		{
			yield break;
		}

		foreach (JsonPropertyInfo property in typeInfo.Properties)
		{
			if (!IsPopulatedByDeserialization(typeInfo, property))
			{
				continue;
			}

			// The walk never descends through a property-level [JsonConverter] (see GraphValidator.Walk),
			// so nothing behind one is reachable; following it would only claim and buffer the holder
			// for nothing.
			if (property.CustomConverter is not null)
			{
				continue;
			}

			foreach (Type reachable in UnwrapMemberType(property.PropertyType))
			{
				yield return reachable;
			}
		}
	}

	private static readonly ConcurrentDictionary<Type, string?> SetOnlyMemberCache = new();

	/// <summary>
	/// Finds a set-only member, anywhere in the graph a claimed type's walk covers, whose type reaches
	/// a decorated member.
	/// </summary>
	/// <param name="type">The claimed type being read.</param>
	/// <returns>The offending member as <c>Type.Member</c>, or null when there is none.</returns>
	/// <remarks>
	/// System.Text.Json populates a property that has a setter and no getter, but the walk can't read
	/// the materialized value back, so <see cref="IsPopulatedByDeserialization"/> skips it, and so does
	/// reachability. Inside a claimed subtree the walk is the sole validator, so every rule behind such
	/// a member went unchecked and an invalid payload was accepted (#123). The search follows the same
	/// reachable member types as eligibility, from <paramref name="type"/> down, because a holder nested
	/// under a claimed one is materialized factory-free too, whether or not it would be claimed on its own.
	/// A set-only member of a holder that is not claimed at all is unaffected: the member's own type is
	/// claimed and validated by its own converter.
	/// </remarks>
	internal static string? FindSetOnlyMemberReachingRules(Type type) =>
		SetOnlyMemberCache.GetOrAdd(type, SearchSetOnlyMemberReachingRules);

	private static string? SearchSetOnlyMemberReachingRules(Type root)
	{
		HashSet<Type> visited = [];
		Queue<Type> pending = new(UnwrapMemberType(root));

		while (pending.Count > 0)
		{
			Type current = pending.Dequeue();

			if (!visited.Add(current))
			{
				continue;
			}

			if (FindDirectSetOnlyMemberReachingRules(current) is JsonPropertyInfo property)
			{
				return $"{current.Name}.{property.Name}";
			}

			foreach (Type memberType in EnumerateReachableMemberTypes(current))
			{
				pending.Enqueue(memberType);
			}
		}

		return null;
	}

	/// <summary>
	/// Finds a member of <paramref name="type"/> itself that has a setter, no getter and no
	/// property-level converter, and whose type reaches a decorated member.
	/// </summary>
	/// <param name="type">The type whose own members are checked.</param>
	/// <returns>The first such member, or null.</returns>
	private static JsonPropertyInfo? FindDirectSetOnlyMemberReachingRules(Type type)
	{
		if (IsKeyValuePair(type) || TryGetTypeInfo(FieldAwareProbeOptions, type) is not JsonTypeInfo typeInfo)
		{
			return null;
		}

		return typeInfo.Properties.FirstOrDefault(property =>
			property.Get is null
			&& property.Set is not null
			&& property.CustomConverter is null
			&& UnwrapMemberType(property.PropertyType).Any(HasRules));
	}

	/// <summary>
	/// Unwraps a member's declared type to the types the walk reaches through it.
	/// </summary>
	/// <param name="type">The member's declared type.</param>
	/// <returns>The member type itself, or its element/value types when it is a collection.</returns>
	private static IEnumerable<Type> UnwrapMemberType(Type type)
	{
		// A `T?` member reaches `T`: `Nullable<T>`'s own contract has no properties, so without
		// the unwrap a holder reaching a decorated struct only through `T?` went unclaimed and the
		// struct was validated on its own, losing its path and every violation after the first.
		Type memberType = UnwrapNullable(type);

		return IsSequence(memberType)
			? EnumerateElementTypes(memberType)
			: [memberType];
	}

	/// <summary>
	/// Determines whether a member type is read from JSON as a collection whose elements the walk reaches.
	/// </summary>
	/// <param name="type">The candidate type, already unwrapped from <see cref="Nullable{T}"/>.</param>
	/// <returns>True for any <see cref="IEnumerable"/> other than <see cref="string"/>, and for <see cref="Memory{T}"/> and <see cref="ReadOnlyMemory{T}"/>.</returns>
	private static bool IsSequence(Type type) =>
		type != typeof(string) && (typeof(IEnumerable).IsAssignableFrom(type) || IsMemory(type));

	/// <summary>
	/// Determines whether a type is a closed <see cref="Memory{T}"/> or <see cref="ReadOnlyMemory{T}"/>.
	/// </summary>
	/// <param name="type">The candidate type.</param>
	/// <returns>True for <c>Memory&lt;T&gt;</c> and <c>ReadOnlyMemory&lt;T&gt;</c>.</returns>
	/// <remarks>
	/// System.Text.Json reads both from a JSON array, but neither implements <see cref="IEnumerable"/>,
	/// so without asking for them by name the walk neither claimed a holder reaching rules through one
	/// nor descended into its elements, and a claimed holder's elements went unvalidated (#101).
	/// </remarks>
	internal static bool IsMemory(Type type) =>
		type.IsGenericType
		&& (type.GetGenericTypeDefinition() == typeof(Memory<>) || type.GetGenericTypeDefinition() == typeof(ReadOnlyMemory<>));

	/// <summary>
	/// Determines whether a type is a closed <see cref="KeyValuePair{TKey, TValue}"/>.
	/// </summary>
	/// <param name="type">The candidate type.</param>
	/// <returns>True for any <c>KeyValuePair&lt;TKey, TValue&gt;</c>.</returns>
	internal static bool IsKeyValuePair(Type type) =>
		type.IsGenericType && type.GetGenericTypeDefinition() == typeof(KeyValuePair<,>);

	/// <summary>
	/// Unwraps a collection type all the way down to the element types it ultimately holds, so that
	/// a nested collection such as <c>List&lt;List&lt;T&gt;&gt;</c>, <c>T[][]</c> or
	/// <c>Dictionary&lt;string, List&lt;T&gt;&gt;</c> yields <c>T</c> rather than a collection type
	/// that eligibility would then discard.
	/// </summary>
	/// <param name="type">The collection type to inspect.</param>
	/// <returns>The non-collection element types reachable through the collection.</returns>
	/// <remarks>
	/// Unwrapping only one level left the holder of a nested collection unclaimed, because the
	/// single unwrap produced another <see cref="IEnumerable"/>, which
	/// <see cref="IsExcludedFromEligibility"/> rejects. Validation still happened -- the innermost
	/// type is claimed independently -- but every path lost its prefix, reporting <c>Tuning</c>
	/// where <c>Grid[0][0].Tuning</c> was meant, which defeats the whole point of claiming
	/// containers transitively.
	/// </remarks>
	private static IEnumerable<Type> EnumerateElementTypes(Type type)
	{
		HashSet<Type> visited = [];
		Queue<Type> pending = new();

		pending.Enqueue(type);

		while (pending.Count > 0)
		{
			// A collection type can reach itself (e.g. `class Tree : List<Tree>`), so unwrapping has
			// to be cycle-protected exactly like the reachability walk above.
			Type current = pending.Dequeue();

			if (!visited.Add(current))
			{
				continue;
			}

			foreach (Type immediateElement in EnumerateImmediateElementTypes(current))
			{
				Type element = UnwrapNullable(immediateElement);

				if (IsSequence(element))
				{
					pending.Enqueue(element);
				}
				else
				{
					yield return element;
				}
			}
		}
	}

	/// <summary>
	/// Unwraps <see cref="Nullable{T}"/> to <c>T</c>, leaving every other type as it is.
	/// </summary>
	/// <param name="type">The candidate type.</param>
	/// <returns>The underlying type of a nullable value type, otherwise <paramref name="type"/>.</returns>
	private static Type UnwrapNullable(Type type) => Nullable.GetUnderlyingType(type) ?? type;

	/// <summary>
	/// Determines the element type of a sequence, or the value type of a dictionary, from its
	/// generic collection interfaces.
	/// </summary>
	/// <param name="type">The collection type to inspect.</param>
	/// <returns>Zero or one type: the dictionary value type if the collection is a dictionary, otherwise the sequence element type.</returns>
	private static IEnumerable<Type> EnumerateImmediateElementTypes(Type type)
	{
		if (IsMemory(type))
		{
			yield return type.GetGenericArguments()[0];
			yield break;
		}

		// GetInterfaces on an interface type leaves out the interface itself, so a member declared as
		// IEnumerable<T> or IDictionary<K,V> would otherwise have no element type at all.
		Type[] candidates = type.IsInterface ? [type, .. type.GetInterfaces()] : type.GetInterfaces();

		foreach (Type candidateInterface in candidates)
		{
			if (candidateInterface.IsGenericType
				&& (candidateInterface.GetGenericTypeDefinition() == typeof(IDictionary<,>)
					|| candidateInterface.GetGenericTypeDefinition() == typeof(IReadOnlyDictionary<,>)))
			{
				yield return candidateInterface.GetGenericArguments()[1];
				yield break;
			}
		}

		foreach (Type candidateInterface in candidates)
		{
			if (candidateInterface.IsGenericType && candidateInterface.GetGenericTypeDefinition() == typeof(IEnumerable<>))
			{
				yield return candidateInterface.GetGenericArguments()[0];
				yield break;
			}
		}
	}

	[SuppressMessage("Style", "IDE0028:Collection initialization can be simplified", Justification = "A collection expression does not compile for ConditionalWeakTable on netstandard2.0.")]
	private static readonly ConditionalWeakTable<JsonSerializerOptions, JsonSerializerOptions> ResolverEnsuredOptionsCache = new();

	/// <summary>
	/// Gets the System.Text.Json contract metadata for a type under a given set of options, or null
	/// if the resolver cannot supply one.
	/// </summary>
	/// <param name="options">The options whose contract resolver describes the type.</param>
	/// <param name="type">The type to get metadata for.</param>
	/// <returns>The type's contract metadata, or null when the type is not supported by the resolver.</returns>
	/// <remarks>
	/// Observed empirically: an options instance whose resolver has never been consulted throws
	/// <see cref="NotSupportedException"/> here, not <see cref="InvalidOperationException"/> as
	/// might be assumed from the exception's usual role elsewhere in System.Text.Json. Rather than
	/// require every caller to pre-configure a resolver -- <c>RequirementRuleCompilerTests</c>
	/// legitimately calls <see cref="Compile"/> with a bare, never-configured
	/// <see cref="JsonSerializerOptions"/>, and mutating a caller's own options object in place is
	/// unsafe (the <see cref="JsonSerializerOptions.TypeInfoResolver"/> setter throws if the
	/// instance has already been locked by prior use elsewhere) -- this method transparently
	/// substitutes a cached, resolver-equipped clone for any options instance that does not already
	/// have one, preserving every other setting (naming policy, <c>IncludeFields</c>, etc.) from the
	/// original. Both exceptions are still caught defensively for any type shape the resolver
	/// genuinely cannot describe even once configured.
	/// </remarks>
	internal static JsonTypeInfo? TryGetTypeInfo(JsonSerializerOptions options, Type type)
	{
		JsonSerializerOptions effective = options.TypeInfoResolver is not null
			? options
			: ResolverEnsuredOptionsCache.GetValue(options, static o => new JsonSerializerOptions(o) { TypeInfoResolver = new DefaultJsonTypeInfoResolver() });

		try
		{
			return effective.GetTypeInfo(type);
		}
		catch (InvalidOperationException)
		{
			return null;
		}
		catch (NotSupportedException)
		{
			return null;
		}
	}

	/// <summary>
	/// Determines whether System.Text.Json would actually populate a member during deserialization
	/// -- i.e. whether validating it against the incoming JSON means anything at all.
	/// </summary>
	/// <param name="declaringTypeInfo">
	/// The contract the property belongs to: the type being deserialized, which for an inherited
	/// property is not the type that declares it in C#.
	/// </param>
	/// <param name="property">The property to check.</param>
	/// <returns>True when the property is directly settable, populated in place, or bound to a deserialization constructor parameter.</returns>
	/// <remarks>
	/// A property with a setter is always populated (this covers records and <c>init</c>-only
	/// properties too, both of which report a non-null <see cref="JsonPropertyInfo.Set"/>). A
	/// get-only property is populated when <c>JsonObjectCreationHandling.Populate</c> applies to it
	/// -- System.Text.Json then fills the instance the getter already returns, so deserialization
	/// does reach it -- or when a parameter of the constructor System.Text.Json would actually
	/// select (see <see cref="SelectDeserializationConstructor"/>) binds to it, detected here by an
	/// ordinal-insensitive name match against that one constructor's parameters -- not every public
	/// constructor the type happens to declare, which would treat a get-only property as populated
	/// merely because some unrelated convenience overload happens to have a same-named parameter.
	/// This is an approximation of System.Text.Json's own constructor-parameter binding, not a
	/// faithful reproduction of it -- the precise answer,
	/// <c>JsonPropertyInfo.AssociatedParameter</c>, is only available on net9.0+, and this library
	/// also targets net7.0, net8.0, netstandard2.0 and netstandard2.1.
	/// <para>
	/// The <c>Populate</c> case exists so the holder of such a property is <em>claimed</em>, which is
	/// what routes it through <see cref="SerializerFeatureGuard.EnsureCanRead"/> and turns silent
	/// data loss into a named error. Without it, a holder whose only decorated member sits behind a
	/// populated get-only property was never claimed, the guard was never asked about it, and the
	/// converter for the inner type returned a fresh instance that the holder had no setter to
	/// accept -- discarding the payload entirely.
	/// </para>
	/// </remarks>
	internal static bool IsPopulatedByDeserialization(JsonTypeInfo declaringTypeInfo, JsonPropertyInfo property)
	{
		if (property.Get is null)
		{
			return false;
		}

		if (property.Set is not null)
		{
			return true;
		}

		return SerializerFeatureGuard.PopulatesInPlace(declaringTypeInfo, property) || IsConstructorBound(declaringTypeInfo.Type, property);
	}

	/// <summary>
	/// Determines whether a get-only property is bound to a parameter of the constructor System.Text.Json
	/// would use for <paramref name="deserializedType"/>.
	/// </summary>
	/// <param name="deserializedType">The type being deserialized.</param>
	/// <param name="property">The property to check.</param>
	/// <returns>True when a parameter of that constructor binds to the property.</returns>
	/// <remarks>
	/// The constructor comes from the type being deserialized, never from the property's C# declaring
	/// type: System.Text.Json constructs the former, so for an inherited get-only property the base
	/// class's constructor is irrelevant. Asking the base claimed a property the derived constructor
	/// never binds, then validated a default instance against JSON the serializer discarded.
	/// </remarks>
	private static bool IsConstructorBound(Type deserializedType, JsonPropertyInfo property)
	{
		if (property.AttributeProvider is not MemberInfo member)
		{
			return false;
		}

		ConstructorInfo? constructor = SelectDeserializationConstructor(deserializedType);

		if (constructor is null)
		{
			return false;
		}

		foreach (ParameterInfo parameter in constructor.GetParameters())
		{
			if (string.Equals(parameter.Name, member.Name, StringComparison.OrdinalIgnoreCase))
			{
				return true;
			}
		}

		return false;
	}

	/// <summary>
	/// Approximates System.Text.Json's own deserialization constructor selection: an explicit
	/// <c>[JsonConstructor]</c> wins outright; a value type without one is treated as using its
	/// implicit parameterless constructor; otherwise a public parameterless constructor is preferred (and
	/// binds no properties at all, since it takes no parameters); otherwise a single public
	/// parameterized constructor is used; otherwise the choice is genuinely ambiguous between
	/// multiple candidate constructors and no constructor is treated as authoritative for binding
	/// purposes.
	/// </summary>
	/// <param name="type">The type to select a deserialization constructor for.</param>
	/// <returns>The constructor System.Text.Json would select, or null when no constructor binds properties.</returns>
	/// <remarks>
	/// This is an approximation, not a faithful reproduction. It is deliberately conservative where it
	/// diverges: returning null costs enforcement on a get-only property, whereas returning a
	/// constructor System.Text.Json would not have used costs a false positive against a member the
	/// payload never touched.
	/// <para>
	/// A non-public constructor carrying <c>[JsonConstructor]</c> is considered only when the running
	/// System.Text.Json honours one, which 8.0 and later do and net7.0's in-box copy does not. That is
	/// the usual shape of an immutable model, and missing it left the holder unclaimed, so each
	/// decorated child was validated on its own: violations lost their path prefix, and every one
	/// after the first was never reported. The answer comes from <see cref="NonPublicJsonConstructorSupport"/>,
	/// a one-time runtime probe, because this library uses no conditional compilation.
	/// </para>
	/// </remarks>
	private static ConstructorInfo? SelectDeserializationConstructor(Type type)
	{
		ConstructorInfo[] publicConstructors = type.GetConstructors();

		ConstructorInfo[] annotatableConstructors = NonPublicJsonConstructorSupport.IsHonoured
			? type.GetConstructors(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
			: publicConstructors;

		ConstructorInfo[] jsonConstructors =
			[.. annotatableConstructors.Where(constructor => constructor.IsDefined(typeof(JsonConstructorAttribute), inherit: true))];

		if (jsonConstructors.Length == 1)
		{
			return jsonConstructors[0];
		}

		if (type.IsValueType)
		{
			// A value type always has an implicit parameterless constructor, which
			// Type.GetConstructors() does not report. Absent an explicit [JsonConstructor],
			// System.Text.Json is taken here to use it rather than any parameterized constructor the
			// struct declares -- so no property is treated as constructor-bound, and a get-only
			// property is not validated against a payload the serializer discarded.
			//
			// Like the rest of this method that is an approximation rather than a guarantee, and it
			// is deliberately the conservative one: returning null costs enforcement, whereas
			// naming the wrong constructor costs a false positive. Positional record structs are
			// unaffected either way -- their members report a non-null Set and never reach here.
			return null;
		}

		ConstructorInfo? parameterless = Array.Find(publicConstructors, constructor => constructor.GetParameters().Length == 0);

		if (parameterless is not null)
		{
			return parameterless;
		}

		ConstructorInfo[] parameterized = [.. publicConstructors.Where(constructor => constructor.GetParameters().Length > 0)];

		return parameterized.Length == 1 ? parameterized[0] : null;
	}

	/// <summary>
	/// Answers, once per process, whether the running System.Text.Json honours <c>[JsonConstructor]</c>
	/// on a non-public constructor.
	/// </summary>
	/// <remarks>
	/// Answered by deserializing <see cref="NonPublicConstructorProbe"/>, whose only constructor is a
	/// private one carrying the attribute. A System.Text.Json that ignores it finds no usable
	/// constructor and refuses the type. Kept in its own class so the probe runs on first use rather
	/// than as part of this type's initialization.
	/// </remarks>
	internal static class NonPublicJsonConstructorSupport
	{
		internal static readonly bool IsHonoured = CanConstruct(typeof(NonPublicConstructorProbe));

		/// <summary>
		/// Reports whether System.Text.Json can construct <paramref name="probeType"/> from a
		/// one-property payload, <c>{"Value":1}</c>.
		/// </summary>
		/// <param name="probeType">A type whose only route to construction is the one being asked about.</param>
		/// <returns>True when deserialization produced an instance; false when System.Text.Json refused the type.</returns>
		internal static bool CanConstruct(Type probeType)
		{
			try
			{
				return JsonSerializer.Deserialize("""{"Value":1}""", probeType, FieldAwareProbeOptions) is not null;
			}
			catch (NotSupportedException)
			{
				return false;
			}
			catch (InvalidOperationException)
			{
				return false;
			}
		}
	}

	/// <summary>
	/// A type System.Text.Json can only construct by honouring a private <c>[JsonConstructor]</c>.
	/// </summary>
	private sealed class NonPublicConstructorProbe
	{
		[SuppressMessage("CodeQuality", "IDE0051:Remove unused private members", Justification = "System.Text.Json calls this constructor through [JsonConstructor]; being private is the point of the probe.")]
		[JsonConstructor]
		private NonPublicConstructorProbe(int value) => Value = value;

		public int Value { get; }
	}
}
