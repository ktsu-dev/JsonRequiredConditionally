// Copyright (c) 2023-2026 ktsu-dev contributors

namespace ktsu.JsonRequiredConditionally;

using System.Collections;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

/// <summary>
/// Walks a materialized object graph alongside the JSON it came from, applying requirement rules at
/// every level.
/// </summary>
/// <remarks>
/// Recursion is driven by the JSON element tree, which is finite, so a cyclic object graph cannot
/// cause unbounded descent.
/// </remarks>
internal static class GraphValidator
{
	/// <summary>
	/// Validates an object and everything beneath it, throwing if any requirement is unmet.
	/// </summary>
	/// <param name="element">The JSON the object was materialized from.</param>
	/// <param name="instance">The materialized object.</param>
	/// <param name="plainOptions">
	/// The factory-free options the object was actually materialized through. Its own
	/// <see cref="JsonTypeInfo"/> model -- not a reflection re-implementation of it -- drives which
	/// members the walk descends into, so it agrees exactly with what System.Text.Json itself
	/// populated.
	/// </param>
	/// <param name="userOptions">The caller's own options, whose naming policy and case sensitivity apply to rule evaluation.</param>
	/// <exception cref="JsonRequiredConditionallyException">
	/// Violations are collected into two categories as the walk descends: properties absent from
	/// the payload, and properties present but empty. Both categories accumulate across the whole
	/// graph before this single exception is thrown at the end, carrying every unmet requirement of
	/// either kind rather than stopping at the first.
	/// </exception>
	internal static void Validate(JsonElement element, object instance, JsonSerializerOptions plainOptions, JsonSerializerOptions userOptions)
	{
		StringComparer comparer = userOptions.PropertyNameCaseInsensitive
			? StringComparer.OrdinalIgnoreCase
			: StringComparer.Ordinal;

		ViolationCollector violations = new();

		// Descend rather than Walk: a claimed root can be a list or dictionary, whose elements are
		// reported as [0].Tuning or a.Tuning. Walk handles only an object.
		Descend(element, instance, plainOptions, userOptions, comparer, string.Empty, violations);

		if (violations.Any)
		{
			throw new JsonRequiredConditionallyException(violations.Missing, violations.Empty);
		}
	}

	private static void Walk(
		JsonElement element,
		object instance,
		JsonSerializerOptions plainOptions,
		JsonSerializerOptions userOptions,
		StringComparer comparer,
		string path,
		ViolationCollector violations)
	{
		if (element.ValueKind != JsonValueKind.Object)
		{
			return;
		}

		Type type = instance.GetType();

		if (RequirementRuleCompiler.HasRules(type))
		{
			HashSet<string> present = PresenceScanner.ScanPropertyNames(element, comparer);

			// plainOptions, not userOptions: System.Text.Json leaves JsonTypeInfo.Properties empty
			// for a type carrying its own converter, and a claimed type's JsonTypeInfo under the
			// user's own options is exactly that -- this library's converter. plainOptions is
			// factory-free, so GetRules (via Compile) sees the real member model underneath.
			foreach (RequirementRule rule in RequirementRuleCompiler.GetRules(type, plainOptions))
			{
				if (!present.Contains(rule.JsonName) && rule.IsRequiredFor(instance))
				{
					violations.Missing.Add(Combine(path, rule.JsonName));
				}
			}

			foreach (NonEmptyRule rule in RequirementRuleCompiler.GetNonEmptyRules(type, plainOptions))
			{
				string fullPath = Combine(path, rule.JsonName);

				if (!TryGetProperty(element, rule.JsonName, comparer, userOptions.PropertyNameCaseInsensitive, out JsonElement child))
				{
					// The loop above may already have reported this exact path, when the same member
					// carries both attributes and its sibling condition was satisfied. Violation lists
					// hold only actual failures and are therefore short, so a linear scan costs less
					// than building a set would.
					if (!violations.Missing.Contains(fullPath))
					{
						violations.Missing.Add(fullPath);
					}
				}
				else if (EmptinessInspector.IsEmpty(child))
				{
					violations.Empty.Add(fullPath);
				}
			}
		}

		// A type carrying its own custom converter has an empty Properties list here -- System.Text.Json
		// does not describe what such a converter does internally. The walk simply cannot see beneath
		// it; this is a known, accepted boundary of validating through the materialized graph rather
		// than the token stream, not a false positive or a crash.
		JsonTypeInfo? typeInfo = RequirementRuleCompiler.TryGetTypeInfo(plainOptions, type);

		if (typeInfo is null)
		{
			return;
		}

		foreach (JsonPropertyInfo property in typeInfo.Properties)
		{
			// A member System.Text.Json could never have populated during deserialization must not
			// be validated against the JSON either: its current value is whatever its initializer
			// set, unrelated to this payload.
			if (!RequirementRuleCompiler.IsPopulatedByDeserialization(typeInfo, property))
			{
				continue;
			}

			// A property-level [JsonConverter] read this member's JSON in a shape only that converter
			// knows, so the member type's own rules cannot be matched against it. This is the same
			// boundary a type-level converter draws, which System.Text.Json enforces for us by
			// leaving Properties empty; a property-level one leaves the member type's contract intact,
			// so the walk has to stop here itself.
			if (property.CustomConverter is not null)
			{
				continue;
			}

			// IsPopulatedByDeserialization already confirmed Get is non-null; the compiler cannot
			// see that across the method call.
			object? value = property.Get!(instance);

			if (value is null)
			{
				continue;
			}

			if (TryGetProperty(element, property.Name, comparer, userOptions.PropertyNameCaseInsensitive, out JsonElement child))
			{
				Descend(child, value, plainOptions, userOptions, comparer, Combine(path, property.Name), violations);
			}
		}
	}

	private static void Descend(
		JsonElement element,
		object value,
		JsonSerializerOptions plainOptions,
		JsonSerializerOptions userOptions,
		StringComparer comparer,
		string path,
		ViolationCollector violations)
	{
		switch (element.ValueKind)
		{
			case JsonValueKind.Object when value is IDictionary dictionary:
				DescendDictionary(element, dictionary, EnumerateEntries(dictionary), plainOptions, userOptions, comparer, path, violations);
				break;

			// A type implementing only IDictionary<K,V> or IReadOnlyDictionary<K,V> is still a
			// dictionary to System.Text.Json, which reads it from a JSON object keyed by K. Walking
			// it as a plain object would look for the wrapper's own properties and find none of the
			// value type's rules, silently accepting every violation inside it.
			case JsonValueKind.Object when TryGetGenericDictionaryEntryType(value.GetType(), out Type? entryType):
				DescendDictionary(element, value, EnumerateEntries((IEnumerable)value, entryType!), plainOptions, userOptions, comparer, path, violations);
				break;

			case JsonValueKind.Object when RequirementRuleCompiler.IsKeyValuePair(value.GetType()):
				DescendKeyValuePair(element, value, plainOptions, userOptions, comparer, path, violations);
				break;

			case JsonValueKind.Object:
				Walk(element, value, plainOptions, userOptions, comparer, path, violations);
				break;

			// IList, not IEnumerable: pairing is positional, so it is only sound for a collection whose
			// enumeration order is its payload order. A list that System.Text.Json appends to keeps that
			// order, but a set that also implements IList does not: ImmutableSortedSet<T> keeps comparer
			// order and drops duplicates (#115). Sets, like the sequences that reorder -- Stack<T> (LIFO),
			// SortedSet<T> (comparer order), HashSet<T> (bucket order) -- are not paired by position;
			// see DescendElementwise.
			case JsonValueKind.Array when value is IList list && !IsSet(value.GetType()):
				DescendList(element, list, plainOptions, userOptions, comparer, path, violations);
				break;

			case JsonValueKind.Array when TryGetEnumerableElementType(value.GetType(), out Type? itemType):
				DescendElementwise(element, itemType!, plainOptions, userOptions, comparer, path, violations);
				break;

			// Memory<T> and ReadOnlyMemory<T> are read from a JSON array in payload order but implement
			// neither IList nor IEnumerable, so they are paired through a copy of their elements (#101).
			case JsonValueKind.Array when RequirementRuleCompiler.IsMemory(value.GetType()):
				DescendList(element, CopyMemory(value), plainOptions, userOptions, comparer, path, violations);
				break;

			default:
				break;
		}
	}

	private static void DescendDictionary(
		JsonElement element,
		object dictionary,
		IEnumerable<DictionaryEntry> entries,
		JsonSerializerOptions plainOptions,
		JsonSerializerOptions userOptions,
		StringComparer comparer,
		string path,
		ViolationCollector violations)
	{
		IDictionary<object, (string Name, JsonElement Element)>? parsedKeys = null;
		IDictionary<string, JsonElement>? stringKeys = null;

		// Enumerate the dictionary's own entries rather than indexing it: IDictionary's object-keyed
		// indexer returns null for a key of the wrong CLR type (e.g. int) instead of matching the
		// string key parsed from JSON, and throws outright for some read-only implementations
		// (e.g. ImmutableDictionary). DictionaryEntry enumeration works uniformly for both.
		foreach (DictionaryEntry entry in entries)
		{
			if (entry.Value is null)
			{
				continue;
			}

			// A string, number, enum or other scalar value carries no members, so no rule can sit below
			// it. Skipping it before any lookup means a Dictionary<string, string> of tags or headers
			// is not descended at all (#58).
			if (IsScalar(entry.Value.GetType()))
			{
				continue;
			}

			if (entry.Key is string key)
			{
				// System.Text.Json never matches dictionary keys case-insensitively itself, so "a" and "A"
				// are each paired with their own entry whatever PropertyNameCaseInsensitive says. The
				// dictionary's own key comparer can still fold them into one entry, which keeps the first
				// spelling but the value of the last occurrence, so that occurrence is the one to pair.
				// The names are mapped once, not looked up per entry: JsonElement.TryGetProperty scans
				// the object linearly, which made a dictionary of n entries cost O(n^2) (#58).
				stringKeys ??= MapByKeyComparer(element, dictionary);

				if (stringKeys.TryGetValue(key, out JsonElement child))
				{
					Descend(child, entry.Value, plainOptions, userOptions, comparer, Combine(path, key), violations);
				}

				continue;
			}

			// Any other key type is paired by parsing each JSON property name back into a key, rather
			// than by re-formatting the CLR key as text: System.Text.Json's key formats (ISO 8601 dates,
			// lower-case `true`, case-insensitive Guids, enum names) do not match what ToString gives,
			// and a mismatch silently skipped the entry, and every violation inside it. The parsed keys
			// are mapped under the dictionary's own key comparer, so two names it folds together pair
			// with the occurrence whose value the entry holds, as for string keys above.
			parsedKeys ??= ParseKeys(element, entry.Key.GetType(), GetKeyComparer(dictionary, entry.Key.GetType()), plainOptions);

			if (parsedKeys.TryGetValue(entry.Key, out (string Name, JsonElement Element) match))
			{
				Descend(match.Element, entry.Value, plainOptions, userOptions, comparer, Combine(path, match.Name), violations);
			}
		}
	}

	/// <summary>
	/// Validates the key and value of a <see cref="KeyValuePair{TKey, TValue}"/> against the
	/// <c>Key</c> and <c>Value</c> properties of the JSON object it was read from.
	/// </summary>
	/// <remarks>
	/// System.Text.Json reads a pair through a built-in converter, so its contract has no properties and
	/// <see cref="Walk"/> would find nothing to descend into. Below a claimed holder the pair is
	/// materialized factory-free, which leaves this walk as the only validator of what it holds. The
	/// JSON names are the ones that converter reads: <c>Key</c> and <c>Value</c> through the caller's
	/// naming policy, matched case-insensitively when the caller asks for that.
	/// </remarks>
	private static void DescendKeyValuePair(
		JsonElement element,
		object pair,
		JsonSerializerOptions plainOptions,
		JsonSerializerOptions userOptions,
		StringComparer comparer,
		string path,
		ViolationCollector violations)
	{
		Type type = pair.GetType();

		foreach (string member in KeyValuePairMemberNames)
		{
			object? value = type.GetProperty(member)!.GetValue(pair);

			if (value is null)
			{
				continue;
			}

			string name = userOptions.PropertyNamingPolicy?.ConvertName(member) ?? member;

			if (TryGetProperty(element, name, comparer, userOptions.PropertyNameCaseInsensitive, out JsonElement child))
			{
				Descend(child, value, plainOptions, userOptions, comparer, Combine(path, name), violations);
			}
		}
	}

	private static readonly string[] KeyValuePairMemberNames = ["Key", "Value"];

	/// <summary>
	/// Maps every property name of a JSON object to its value under a string-keyed dictionary's own key
	/// comparer, or ordinally when that comparer is ordinal or cannot be found.
	/// </summary>
	/// <param name="element">The JSON object the dictionary was materialized from.</param>
	/// <param name="dictionary">The materialized dictionary.</param>
	/// <returns>
	/// The names mapped through the dictionary's comparer, a later occurrence replacing an earlier
	/// one as it does during deserialization. Under an ordinal comparer each key matches only its own
	/// exact spelling, and the last occurrence wins, as <see cref="JsonElement.TryGetProperty(string, out JsonElement)"/>
	/// would find it.
	/// </returns>
	/// <remarks>
	/// An equality comparer, as a <see cref="Dictionary{TKey, TValue}"/> has, maps the names into a
	/// <see cref="Dictionary{TKey, TValue}"/> over it. An order-only comparer, as a
	/// <see cref="SortedDictionary{TKey, TValue}"/> or <see cref="SortedList{TKey, TValue}"/> has,
	/// maps them into a <see cref="SortedDictionary{TKey, TValue}"/> over it, so two names fold
	/// together exactly when the dictionary itself folded them.
	/// </remarks>
	private static IDictionary<string, JsonElement> MapByKeyComparer(JsonElement element, object dictionary)
	{
		IDictionary<string, JsonElement> keys = GetKeyComparer(dictionary, typeof(string)) switch
		{
			IEqualityComparer<string> equalityComparer
				when !equalityComparer.Equals(EqualityComparer<string>.Default) && !equalityComparer.Equals(StringComparer.Ordinal)
				=> new Dictionary<string, JsonElement>(equalityComparer),
			IComparer<string> orderComparer when !orderComparer.Equals(StringComparer.Ordinal)
				=> new SortedDictionary<string, JsonElement>(orderComparer),
			_ => new Dictionary<string, JsonElement>(StringComparer.Ordinal),
		};

		foreach (JsonProperty property in element.EnumerateObject())
		{
			keys[property.Name] = property.Value;
		}

		return keys;
	}

	/// <summary>
	/// Reads the key comparer of a dictionary, from the <c>Comparer</c> property that
	/// <see cref="Dictionary{TKey, TValue}"/>, <c>ConcurrentDictionary</c>,
	/// <see cref="SortedDictionary{TKey, TValue}"/> and <see cref="SortedList{TKey, TValue}"/> expose,
	/// or the <c>KeyComparer</c> property of <c>ImmutableDictionary</c>.
	/// </summary>
	/// <param name="dictionary">The materialized dictionary.</param>
	/// <param name="keyType">The CLR type of the dictionary's keys.</param>
	/// <returns>
	/// The comparer, an <see cref="IEqualityComparer{T}"/> or an <see cref="IComparer{T}"/> of
	/// <paramref name="keyType"/>; or <see langword="null"/> when the dictionary exposes neither.
	/// </returns>
	private static object? GetKeyComparer(object dictionary, Type keyType)
	{
		Type type = dictionary.GetType();
		Type equalityComparerType = typeof(IEqualityComparer<>).MakeGenericType(keyType);
		Type orderComparerType = typeof(IComparer<>).MakeGenericType(keyType);

		foreach (string name in KeyComparerPropertyNames)
		{
			PropertyInfo? property;

			try
			{
				property = type.GetProperty(name, BindingFlags.Public | BindingFlags.Instance);
			}
			catch (AmbiguousMatchException)
			{
				continue;
			}

			if (property is not null
				&& property.GetIndexParameters().Length == 0
				&& property.GetValue(dictionary) is { } keyComparer
				&& (equalityComparerType.IsInstanceOfType(keyComparer) || orderComparerType.IsInstanceOfType(keyComparer)))
			{
				return keyComparer;
			}
		}

		return null;
	}

	private static readonly string[] KeyComparerPropertyNames = ["Comparer", "KeyComparer"];

	private static IEnumerable<DictionaryEntry> EnumerateEntries(IDictionary dictionary)
	{
		foreach (DictionaryEntry entry in dictionary)
		{
			yield return entry;
		}
	}

	/// <summary>
	/// Enumerates a generic-only dictionary's <see cref="KeyValuePair{TKey, TValue}"/> entries as
	/// <see cref="DictionaryEntry"/> values, so <see cref="DescendDictionary"/> can pair them the same
	/// way it pairs a non-generic <see cref="IDictionary"/>.
	/// </summary>
	/// <param name="dictionary">The materialized dictionary.</param>
	/// <param name="entryType">Its closed <see cref="KeyValuePair{TKey, TValue}"/> entry type.</param>
	/// <returns>Each entry whose key is not null.</returns>
	private static IEnumerable<DictionaryEntry> EnumerateEntries(IEnumerable dictionary, Type entryType)
	{
		PropertyInfo keyProperty = entryType.GetProperty("Key")!;
		PropertyInfo valueProperty = entryType.GetProperty("Value")!;

		foreach (object? item in dictionary)
		{
			if (item is not null && entryType.IsInstanceOfType(item) && keyProperty.GetValue(item) is { } key)
			{
				yield return new DictionaryEntry(key, valueProperty.GetValue(item));
			}
		}
	}

	/// <summary>
	/// Finds the <see cref="KeyValuePair{TKey, TValue}"/> entry type of a type that implements
	/// <see cref="IDictionary{TKey, TValue}"/> or <see cref="IReadOnlyDictionary{TKey, TValue}"/>.
	/// </summary>
	/// <param name="type">The runtime type of the materialized value.</param>
	/// <param name="entryType">The closed entry type, when one was found.</param>
	/// <returns>True when <paramref name="type"/> is a generic dictionary.</returns>
	private static bool TryGetGenericDictionaryEntryType(Type type, out Type? entryType)
	{
		foreach (Type candidate in type.GetInterfaces())
		{
			if (candidate.IsGenericType
				&& (candidate.GetGenericTypeDefinition() == typeof(IDictionary<,>)
					|| candidate.GetGenericTypeDefinition() == typeof(IReadOnlyDictionary<,>)))
			{
				entryType = typeof(KeyValuePair<,>).MakeGenericType(candidate.GetGenericArguments());
				return true;
			}
		}

		entryType = null;
		return false;
	}

	/// <summary>
	/// Parses every property name of a JSON object into a dictionary key, through the same converter
	/// System.Text.Json used to read the keys when it materialized the dictionary.
	/// </summary>
	/// <param name="element">The JSON object the dictionary was materialized from.</param>
	/// <param name="keyType">The CLR type of the dictionary's keys.</param>
	/// <param name="keyComparer">
	/// The dictionary's own key comparer, from <see cref="GetKeyComparer"/>, or <see langword="null"/>
	/// for default equality.
	/// </param>
	/// <param name="options">The options the dictionary was materialized through.</param>
	/// <returns>Each parsed key, mapped to the property name as written and its value.</returns>
	/// <remarks>
	/// Keys are mapped under <paramref name="keyComparer"/>, so two names fold together exactly when the
	/// dictionary itself folded them. A later occurrence of a folded key replaces an earlier one's value,
	/// as it does during deserialization, while the name of the first is kept, as the dictionary keeps
	/// the first key. A name the converter cannot parse is left out; System.Text.Json would have failed
	/// on it already. A key type with no converter pairs nothing, the same as an unmatched key did before.
	/// </remarks>
	private static IDictionary<object, (string Name, JsonElement Element)> ParseKeys(JsonElement element, Type keyType, object? keyComparer, JsonSerializerOptions options)
	{
		IDictionary<object, (string Name, JsonElement Element)> keys =
			(IDictionary<object, (string Name, JsonElement Element)>)CreateKeyMapMethod.MakeGenericMethod(keyType).Invoke(null, [keyComparer])!;
		JsonConverter converter;

		try
		{
			converter = options.GetConverter(keyType);
		}
		catch (NotSupportedException)
		{
			return keys;
		}

		MethodInfo readKey = ReadKeyMethod.MakeGenericMethod(keyType);

		foreach (JsonProperty property in element.EnumerateObject())
		{
			object? key;

			try
			{
				key = readKey.Invoke(null, [converter, property.Name, options]);
			}
			catch (TargetInvocationException exception) when (exception.InnerException is not null)
			{
				// ReadKey already treats the key converter's own failure as an unparseable name, so
				// anything reaching here is a real fault. Swallowing it skipped the entry, and every
				// violation inside it, without a word.
				ExceptionDispatchInfo.Capture(exception.InnerException).Throw();
				throw;
			}

			if (key is not UnparseableKey and not null)
			{
				keys[key] = keys.TryGetValue(key, out (string Name, JsonElement Element) earlier)
					? (earlier.Name, property.Value)
					: (property.Name, property.Value);
			}
		}

		return keys;
	}

	private static readonly MethodInfo CreateKeyMapMethod =
		typeof(GraphValidator).GetMethod(nameof(CreateKeyMap), BindingFlags.NonPublic | BindingFlags.Static)!;

	/// <summary>
	/// Creates the map <see cref="ParseKeys"/> fills, keyed under a dictionary's own key comparer.
	/// </summary>
	/// <typeparam name="TKey">The dictionary's key type.</typeparam>
	/// <param name="keyComparer">An <see cref="IEqualityComparer{T}"/> or <see cref="IComparer{T}"/> of <typeparamref name="TKey"/>, or <see langword="null"/>.</param>
	/// <returns>
	/// A <see cref="Dictionary{TKey, TValue}"/> over an equality comparer, a
	/// <see cref="SortedDictionary{TKey, TValue}"/> over an order-only one, as the dictionary itself
	/// folds keys; or one with default equality when there is no comparer.
	/// </returns>
	private static IDictionary<object, (string Name, JsonElement Element)> CreateKeyMap<TKey>(object? keyComparer) =>
		keyComparer switch
		{
			IEqualityComparer<TKey> equalityComparer => new Dictionary<object, (string Name, JsonElement Element)>(new KeyEqualityComparer<TKey>(equalityComparer)),
			IComparer<TKey> orderComparer => new SortedDictionary<object, (string Name, JsonElement Element)>(new KeyOrderComparer<TKey>(orderComparer)),
			_ => new Dictionary<object, (string Name, JsonElement Element)>(),
		};

	/// <summary>Applies a typed key equality comparer to boxed keys.</summary>
	/// <typeparam name="TKey">The dictionary's key type.</typeparam>
	private sealed class KeyEqualityComparer<TKey> : IEqualityComparer<object>
	{
		private readonly IEqualityComparer<TKey> inner;

		internal KeyEqualityComparer(IEqualityComparer<TKey> inner) => this.inner = inner;

		public new bool Equals(object? x, object? y) =>
			x is TKey left && y is TKey right ? inner.Equals(left, right) : object.Equals(x, y);

		public int GetHashCode(object obj) => obj is TKey key ? inner.GetHashCode(key!) : obj.GetHashCode();
	}

	/// <summary>Applies a typed key order comparer to boxed keys.</summary>
	/// <typeparam name="TKey">The dictionary's key type.</typeparam>
	private sealed class KeyOrderComparer<TKey> : IComparer<object>
	{
		private readonly IComparer<TKey> inner;

		internal KeyOrderComparer(IComparer<TKey> inner) => this.inner = inner;

		public int Compare(object? x, object? y) => inner.Compare((TKey)x!, (TKey)y!);
	}

	/// <summary>
	/// Stands in for a property name the key converter could not parse, which pairs with nothing.
	/// </summary>
	private sealed class UnparseableKey
	{
		internal static readonly UnparseableKey Instance = new();
	}

	private static readonly MethodInfo ReadKeyMethod =
		typeof(GraphValidator).GetMethod(nameof(ReadKey), BindingFlags.NonPublic | BindingFlags.Static)!;

	/// <summary>
	/// Reads one property name as a dictionary key of type <typeparamref name="TKey"/>.
	/// </summary>
	/// <typeparam name="TKey">The dictionary's key type.</typeparam>
	/// <param name="converter">The converter System.Text.Json uses for <typeparamref name="TKey"/>.</param>
	/// <param name="name">The property name as written in the JSON.</param>
	/// <param name="options">The options the dictionary was materialized through.</param>
	/// <returns>The parsed key, or <see cref="UnparseableKey.Instance"/> when the converter rejects the name.</returns>
	private static object? ReadKey<TKey>(JsonConverter converter, string name, JsonSerializerOptions options)
	{
		// ReadAsPropertyName needs a reader positioned on a property name, so wrap the name in a
		// one-property object and advance to it. The document is written directly rather than
		// through JsonSerializer, whose options-less overloads use the global default resolver and
		// throw when an application has turned off reflection by default.
		using MemoryStream buffer = new();

		using (Utf8JsonWriter writer = new(buffer))
		{
			writer.WriteStartObject();
			writer.WritePropertyName(name);
			writer.WriteNullValue();
			writer.WriteEndObject();
		}

		Utf8JsonReader reader = new(buffer.ToArray());
		reader.Read();
		reader.Read();

		try
		{
			return ((JsonConverter<TKey>)converter).ReadAsPropertyName(ref reader, typeof(TKey), options);
		}
		catch (Exception exception) when (exception is JsonException or FormatException or OverflowException or ArgumentException or InvalidOperationException or NotSupportedException)
		{
			// System.Text.Json would have failed on a name its key converter rejects, so the entry
			// cannot be in the dictionary and there is nothing to pair it with.
			return UnparseableKey.Instance;
		}
	}

	/// <summary>
	/// Validates each element of a JSON array against the list entry materialized from it.
	/// </summary>
	/// <remarks>
	/// Only an <see cref="IList"/> is paired here. Pairing the n-th JSON element with the n-th item a
	/// collection happens to yield is only correct when the two orders agree, and for a reordering
	/// collection they do not: a <see cref="Stack{T}"/> yields its items in reverse, so the rules
	/// compiled for one element would be evaluated against a different one. That misreports in both
	/// directions -- a valid payload rejected because an unrelated item failed to carry a
	/// conditionally required member, and an invalid one accepted because the item that should have
	/// failed was checked against another element's JSON. Other collections go through
	/// <see cref="DescendElementwise"/> instead.
	/// </remarks>
	private static void DescendList(
		JsonElement element,
		IList list,
		JsonSerializerOptions plainOptions,
		JsonSerializerOptions userOptions,
		StringComparer comparer,
		string path,
		ViolationCollector violations)
	{
		// Walk the JSON array's own enumerator rather than indexing the element by position:
		// JsonElement's array indexer falls back to a sequential scan for non-simple elements,
		// making per-index access O(n) and the whole loop O(n^2). The list side is indexed instead,
		// which is O(1) and carries the positional guarantee this pairing depends on.
		int index = 0;

		foreach (JsonElement itemElement in element.EnumerateArray())
		{
			if (index >= list.Count)
			{
				break;
			}

			object? item = list[index];

			if (item is not null)
			{
				Descend(itemElement, item, plainOptions, userOptions, comparer, $"{path}[{index}]", violations);
			}

			index++;
		}
	}

	/// <summary>
	/// Validates each element of a JSON array against a fresh instance materialized from that element
	/// alone, for a collection that is not an <see cref="IList"/>.
	/// </summary>
	/// <remarks>
	/// A <see cref="HashSet{T}"/>, <see cref="Queue{T}"/>, <see cref="LinkedList{T}"/>,
	/// <see cref="Stack{T}"/> or <see cref="SortedSet{T}"/> cannot be paired with its JSON array by
	/// position, because a reordering collection yields its items in a different order and a
	/// de-duplicating one may hold fewer. Pairing anyway would check one element's rules against
	/// another element's JSON (#26). Each element is instead materialized again on its own, through the
	/// same factory-free options the collection was, so the instance and its JSON are paired by
	/// construction and the path carries the element's JSON array index (#51).
	/// </remarks>
	private static void DescendElementwise(
		JsonElement element,
		Type itemType,
		JsonSerializerOptions plainOptions,
		JsonSerializerOptions userOptions,
		StringComparer comparer,
		string path,
		ViolationCollector violations)
	{
		int index = 0;

		foreach (JsonElement itemElement in element.EnumerateArray())
		{
			object? item = MaterializeElement(itemElement, itemType, plainOptions);

			if (item is not null)
			{
				Descend(itemElement, item, plainOptions, userOptions, comparer, $"{path}[{index}]", violations);
			}

			index++;
		}
	}

	/// <summary>
	/// Materializes one JSON array element on its own, or returns <see langword="null"/> when it
	/// cannot be read in isolation.
	/// </summary>
	/// <remarks>
	/// The whole collection was already read through <paramref name="plainOptions"/>, so reading one
	/// of its elements again is not expected to fail. If it does, that element is left unvalidated,
	/// the same boundary the walk already draws beneath a custom converter, rather than failing a
	/// payload System.Text.Json accepted.
	/// </remarks>
	private static object? MaterializeElement(JsonElement itemElement, Type itemType, JsonSerializerOptions plainOptions)
	{
		try
		{
			return itemElement.Deserialize(itemType, plainOptions);
		}
		catch (Exception exception) when (exception is JsonException or NotSupportedException or InvalidOperationException or FormatException or ArgumentException)
		{
			return null;
		}
	}

	/// <summary>
	/// Determines whether a collection is a set, whose order is not its payload order even when it is
	/// also an <see cref="IList"/>.
	/// </summary>
	/// <param name="type">The materialized collection's runtime type.</param>
	/// <returns>
	/// True when the type implements <see cref="ISet{T}"/>, <c>IReadOnlySet&lt;T&gt;</c> or
	/// <c>IImmutableSet&lt;T&gt;</c>. The last two are matched by name, since netstandard2.0 has neither.
	/// </returns>
	private static bool IsSet(Type type) =>
		type.GetInterfaces().Any(candidate => candidate.IsGenericType
			&& candidate.GetGenericTypeDefinition() is { } definition
			&& (definition == typeof(ISet<>) || SetInterfaceNames.Contains(definition.FullName)));

	private static readonly string[] SetInterfaceNames =
		["System.Collections.Generic.IReadOnlySet`1", "System.Collections.Immutable.IImmutableSet`1"];

	/// <summary>
	/// Finds <c>T</c> for a type implementing exactly one <see cref="IEnumerable{T}"/>.
	/// </summary>
	/// <param name="type">The materialized collection's runtime type.</param>
	/// <param name="itemType">The element type, when the method returns <see langword="true"/>.</param>
	/// <returns>Whether the type is a sequence with a single element type.</returns>
	private static bool TryGetEnumerableElementType(Type type, out Type? itemType)
	{
		itemType = null;

		if (type == typeof(string))
		{
			return false;
		}

		Type[] sequences = [.. type.GetInterfaces().Where(candidate => candidate.IsGenericType && candidate.GetGenericTypeDefinition() == typeof(IEnumerable<>))];

		if (sequences.Length != 1)
		{
			return false;
		}

		itemType = sequences[0].GetGenericArguments()[0];
		return true;
	}

	/// <summary>
	/// Copies a boxed <see cref="Memory{T}"/> or <see cref="ReadOnlyMemory{T}"/> into an array.
	/// </summary>
	/// <param name="memory">A value for which <see cref="RequirementRuleCompiler.IsMemory"/> is true.</param>
	/// <returns>A <c>T[]</c> holding the same elements in the same order.</returns>
	/// <remarks>
	/// A copy rather than the span: <see cref="DescendList"/> needs an <see cref="IList"/>, and a span
	/// cannot be boxed. The elements are only read, so a copy of a struct element validates the same.
	/// </remarks>
	private static IList CopyMemory(object memory) =>
		(IList)memory.GetType().GetMethod(nameof(Memory<>.ToArray), Type.EmptyTypes)!.Invoke(memory, null)!;

	/// <summary>
	/// Determines whether a runtime value type is a scalar that has no members to walk, so no rule
	/// can be reached through it.
	/// </summary>
	/// <param name="type">The runtime type of a value.</param>
	/// <returns>True for strings, primitives, enums and the other built-in scalar types.</returns>
	private static bool IsScalar(Type type) =>
		type.IsPrimitive
		|| type.IsEnum
		|| type == typeof(string)
		|| type == typeof(decimal)
		|| type == typeof(DateTime)
		|| type == typeof(DateTimeOffset)
		|| type == typeof(TimeSpan)
		|| type == typeof(Guid);

	private static bool TryGetProperty(
		JsonElement element,
		string name,
		StringComparer comparer,
		bool caseInsensitive,
		out JsonElement value)
	{
		if (!caseInsensitive)
		{
			return element.TryGetProperty(name, out value);
		}

		// System.Text.Json binds the last occurrence of a repeated property name, and under
		// PropertyNameCaseInsensitive every spelling of the name is the same property. The walk has to
		// read that same occurrence, so it keeps the last case-insensitive match rather than taking an
		// exact-case match or the first one, either of which can be an occurrence the binder discarded.
		bool found = false;
		value = default;

		foreach (JsonProperty property in element.EnumerateObject())
		{
			if (comparer.Equals(property.Name, name))
			{
				value = property.Value;
				found = true;
			}
		}

		return found;
	}

	private static string Combine(string prefix, string name) =>
		string.IsNullOrEmpty(prefix) ? name : prefix + "." + name;
}

/// <summary>
/// Accumulates the violations found during one walk, in their two categories.
/// </summary>
/// <remarks>
/// A single parameter carrying both lists, rather than one parameter per category: the walk methods
/// already take seven parameters each, and the two categories are always produced and consumed
/// together.
/// </remarks>
internal sealed class ViolationCollector
{
	/// <summary>
	/// Gets the paths of properties that were required but absent from the payload.
	/// </summary>
	internal List<string> Missing { get; } = [];

	/// <summary>
	/// Gets the paths of properties that were present but carried an empty value.
	/// </summary>
	internal List<string> Empty { get; } = [];

	/// <summary>
	/// Gets a value indicating whether any violation was collected.
	/// </summary>
	internal bool Any => Missing.Count > 0 || Empty.Count > 0;
}
