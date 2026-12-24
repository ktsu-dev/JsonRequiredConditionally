// Copyright (c) 2023-2026 ktsu-dev contributors

namespace ktsu.JsonRequiredConditionally.Tests;

using System.Text.Json;
using System.Text.Json.Serialization;

[TestClass]
public class NestingTests
{
	private static JsonSerializerOptions CreateOptions() =>
		new() { Converters = { new JsonStringEnumConverter(), new JsonRequiredConditionallyConverterFactory() } };

	private static JsonSerializerOptions CreatePlainOptions() =>
		new() { Converters = { new JsonStringEnumConverter() } };

	[TestMethod]
	public void NestedObjectIsValidated()
	{
		Assert.ThrowsExactly<JsonRequiredConditionallyException>(
			() => JsonSerializer.Deserialize<OuterConfig>(
				"""{"Label":"x","Child":{"Kind":"Advanced"}}""", CreateOptions()));
	}

	[TestMethod]
	public void ValidNestedObjectDeserializes()
	{
		OuterConfig? outer = JsonSerializer.Deserialize<OuterConfig>(
			"""{"Label":"x","Child":{"Kind":"Advanced","Tuning":"fast"}}""", CreateOptions());

		Assert.IsNotNull(outer);
		Assert.AreEqual("fast", outer.Child!.Tuning);
	}

	[TestMethod]
	public void ListElementsAreValidated()
	{
		JsonRequiredConditionallyException exception = Assert.ThrowsExactly<JsonRequiredConditionallyException>(
			() => JsonSerializer.Deserialize<CollectionConfig>(
				"""{"Items":[{"Kind":"Basic"},{"Kind":"Advanced"}],"Lookup":{}}""", CreateOptions()));

		Assert.AreSequenceEqual(new List<string> { "Items[1].Tuning" }, [.. exception.MissingProperties], Microsoft.VisualStudio.TestTools.UnitTesting.SequenceOrder.InAnyOrder);
	}

	[TestMethod]
	public void DictionaryValuesAreValidated()
	{
		JsonRequiredConditionallyException exception = Assert.ThrowsExactly<JsonRequiredConditionallyException>(
			() => JsonSerializer.Deserialize<CollectionConfig>(
				"""{"Items":[],"Lookup":{"a":{"Kind":"Advanced"}}}""", CreateOptions()));

		Assert.AreSequenceEqual(new List<string> { "Lookup.a.Tuning" }, [.. exception.MissingProperties], Microsoft.VisualStudio.TestTools.UnitTesting.SequenceOrder.InAnyOrder);
	}

	[TestMethod]
	public void GenericOnlyDictionaryValuesAreValidated()
	{
		// The holder is claimed through the dictionary's value type, so it is materialized
		// factory-free and this walk is the only thing that validates the entries.
		JsonRequiredConditionallyException exception = Assert.ThrowsExactly<JsonRequiredConditionallyException>(
			() => JsonSerializer.Deserialize<GenericOnlyDictionaryHolder>(
				"""{"Items":{"a":{"Kind":"Basic"},"b":{"Kind":"Advanced"}}}""", CreateOptions()));

		Assert.AreSequenceEqual(new List<string> { "Items.b.Tuning" }, [.. exception.MissingProperties], Microsoft.VisualStudio.TestTools.UnitTesting.SequenceOrder.InAnyOrder);
	}

	[TestMethod]
	public void IntKeyedGenericOnlyDictionaryValuesAreValidated()
	{
		JsonRequiredConditionallyException exception = Assert.ThrowsExactly<JsonRequiredConditionallyException>(
			() => JsonSerializer.Deserialize<IntKeyedGenericOnlyDictionaryHolder>(
				"""{"Items":{"1":{"Kind":"Advanced"}}}""", CreateOptions()));

		Assert.AreSequenceEqual(new List<string> { "Items.1.Tuning" }, [.. exception.MissingProperties], Microsoft.VisualStudio.TestTools.UnitTesting.SequenceOrder.InAnyOrder);
	}

	[TestMethod]
	public void ValidGenericOnlyDictionaryDeserializes()
	{
		GenericOnlyDictionaryHolder? holder = JsonSerializer.Deserialize<GenericOnlyDictionaryHolder>(
			"""{"Items":{"a":{"Kind":"Advanced","Tuning":"fast"}}}""", CreateOptions());

		Assert.AreEqual("fast", holder?.Items["a"].Tuning);
	}

	[TestMethod]
	public void CaseInsensitiveDictionaryValidatesTheOccurrenceItKeeps()
	{
		// The comparer folds "a" and "A" into one entry that keeps the spelling "a" but the value of
		// "A", which lacks Tuning.
		JsonRequiredConditionallyException exception = Assert.ThrowsExactly<JsonRequiredConditionallyException>(
			() => JsonSerializer.Deserialize<CaseInsensitiveDictionaryHolder>(
				"""{"Map":{"a":{"Kind":"Advanced","Tuning":"x"},"A":{"Kind":"Advanced"}}}""", CreateOptions()));

		Assert.AreSequenceEqual(new List<string> { "Map.a.Tuning" }, [.. exception.MissingProperties]);
	}

	[TestMethod]
	public void CaseInsensitiveDictionaryAcceptsAValidKeptOccurrence()
	{
		CaseInsensitiveDictionaryHolder? holder = JsonSerializer.Deserialize<CaseInsensitiveDictionaryHolder>(
			"""{"Map":{"a":{"Kind":"Advanced"},"A":{"Kind":"Advanced","Tuning":"x"}}}""", CreateOptions());

		Assert.AreEqual("x", holder?.Map["a"].Tuning);
	}

	[TestMethod]
	public void CaseInsensitiveSortedDictionaryValidatesTheOccurrenceItKeeps()
	{
		// An order-only comparer folds "a" and "A" just as an equality comparer does: the entry keeps
		// the spelling "a" but the value of "A", which lacks Tuning.
		JsonRequiredConditionallyException exception = Assert.ThrowsExactly<JsonRequiredConditionallyException>(
			() => JsonSerializer.Deserialize<CaseInsensitiveSortedDictionaryHolder>(
				"""{"Map":{"a":{"Kind":"Advanced","Tuning":"x"},"A":{"Kind":"Advanced"}}}""", CreateOptions()));

		Assert.AreSequenceEqual(new List<string> { "Map.a.Tuning" }, [.. exception.MissingProperties]);
	}

	[TestMethod]
	public void CaseInsensitiveSortedDictionaryAcceptsAValidKeptOccurrence()
	{
		CaseInsensitiveSortedDictionaryHolder? holder = JsonSerializer.Deserialize<CaseInsensitiveSortedDictionaryHolder>(
			"""{"Map":{"a":{"Kind":"Advanced"},"A":{"Kind":"Advanced","Tuning":"x"}}}""", CreateOptions());

		Assert.AreEqual("x", holder?.Map["a"].Tuning);
	}

	[TestMethod]
	public void NonStringKeyComparerDictionaryValidatesTheOccurrenceItKeeps()
	{
		// The comparer folds 1 and 11 into one entry that keeps the key 1 but the value of "11",
		// which lacks Tuning.
		JsonRequiredConditionallyException exception = Assert.ThrowsExactly<JsonRequiredConditionallyException>(
			() => JsonSerializer.Deserialize<ModTenDictionaryHolder>(
				"""{"Map":{"1":{"Kind":"Advanced","Tuning":"x"},"11":{"Kind":"Advanced"}}}""", CreateOptions()));

		Assert.AreSequenceEqual(new List<string> { "Map.1.Tuning" }, [.. exception.MissingProperties]);
	}

	[TestMethod]
	public void NonStringKeyComparerDictionaryAcceptsAValidKeptOccurrence()
	{
		ModTenDictionaryHolder? holder = JsonSerializer.Deserialize<ModTenDictionaryHolder>(
			"""{"Map":{"1":{"Kind":"Advanced"},"11":{"Kind":"Advanced","Tuning":"x"}}}""", CreateOptions());

		Assert.AreEqual("x", holder?.Map[1].Tuning);
	}

	[TestMethod]
	public void NonStringKeyOrderComparerSortedDictionaryValidatesTheOccurrenceItKeeps()
	{
		JsonRequiredConditionallyException exception = Assert.ThrowsExactly<JsonRequiredConditionallyException>(
			() => JsonSerializer.Deserialize<ModTenSortedDictionaryHolder>(
				"""{"Map":{"1":{"Kind":"Advanced","Tuning":"x"},"11":{"Kind":"Advanced"}}}""", CreateOptions()));

		Assert.AreSequenceEqual(new List<string> { "Map.1.Tuning" }, [.. exception.MissingProperties]);
	}

	[TestMethod]
	public void NonStringKeyOrderComparerSortedDictionaryAcceptsAValidKeptOccurrence()
	{
		ModTenSortedDictionaryHolder? holder = JsonSerializer.Deserialize<ModTenSortedDictionaryHolder>(
			"""{"Map":{"1":{"Kind":"Advanced"},"11":{"Kind":"Advanced","Tuning":"x"}}}""", CreateOptions());

		Assert.AreEqual("x", holder?.Map[1].Tuning);
	}

	[TestMethod]
	public void CaseInsensitiveSortedListValidatesTheOccurrenceItKeeps()
	{
		JsonRequiredConditionallyException exception = Assert.ThrowsExactly<JsonRequiredConditionallyException>(
			() => JsonSerializer.Deserialize<CaseInsensitiveSortedListHolder>(
				"""{"Map":{"a":{"Kind":"Advanced","Tuning":"x"},"A":{"Kind":"Advanced"}}}""", CreateOptions()));

		Assert.AreSequenceEqual(new List<string> { "Map.a.Tuning" }, [.. exception.MissingProperties]);
	}

	[TestMethod]
	public void CaseInsensitiveSortedListAcceptsAValidKeptOccurrence()
	{
		CaseInsensitiveSortedListHolder? holder = JsonSerializer.Deserialize<CaseInsensitiveSortedListHolder>(
			"""{"Map":{"a":{"Kind":"Advanced"},"A":{"Kind":"Advanced","Tuning":"x"}}}""", CreateOptions());

		Assert.AreEqual("x", holder?.Map["a"].Tuning);
	}

	[TestMethod]
	public void IntKeyedDictionaryValuesAreValidated()
	{
		JsonRequiredConditionallyException exception = Assert.ThrowsExactly<JsonRequiredConditionallyException>(
			() => JsonSerializer.Deserialize<IntKeyedDictionaryConfig>(
				"""{"Items":{"1":{"Kind":"Advanced"}}}""", CreateOptions()));

		Assert.AreSequenceEqual(new List<string> { "Items.1.Tuning" }, [.. exception.MissingProperties], Microsoft.VisualStudio.TestTools.UnitTesting.SequenceOrder.InAnyOrder);
	}

	[TestMethod]
	public void DateTimeKeyedDictionaryValuesAreValidated() =>
		AssertKeyedViolation<DateTime>("2024-01-01T00:00:00");

	[TestMethod]
	public void DateTimeOffsetKeyedDictionaryValuesAreValidated() =>
		AssertKeyedViolation<DateTimeOffset>("2024-01-01T00:00:00+10:00");

	[TestMethod]
	public void DateOnlyKeyedDictionaryValuesAreValidated() =>
		AssertKeyedViolation<DateOnly>("2024-01-01");

	[TestMethod]
	public void BoolKeyedDictionaryValuesAreValidated() =>
		AssertKeyedViolation<bool>("true");

	[TestMethod]
	public void GuidKeyedDictionaryValuesAreValidated() =>
		AssertKeyedViolation<Guid>("0F8FAD5B-D9CB-469F-A165-70867728950E");

	[TestMethod]
	public void EnumKeyedDictionaryValuesAreValidated() =>
		AssertKeyedViolation<Kind>("Advanced");

	[TestMethod]
	public void DoubleKeyedDictionaryValuesAreValidated() =>
		AssertKeyedViolation<double>("1.5");

	[TestMethod]
	public void ValidDateTimeKeyedDictionaryDeserializes()
	{
		KeyedDictionaryConfig<DateTime>? config = JsonSerializer.Deserialize<KeyedDictionaryConfig<DateTime>>(
			"""{"Map":{"2024-01-01T00:00:00":{"Kind":"Advanced","Tuning":"fast"},"2024-01-02T00:00:00":{"Kind":"Basic"}}}""", CreateOptions());

		Assert.IsNotNull(config);
		Assert.HasCount(2, config.Map);
	}

	[TestMethod]
	public void PropertyNameTheKeyConverterRejectsPairsWithNothing()
	{
		// System.Text.Json would refuse this payload itself, so the walk is driven directly with a
		// dictionary that holds only the parseable entry, as if the rejected one had never matched.
		JsonSerializerOptions options = CreateOptions();
		using JsonDocument document = JsonDocument.Parse("""{"Map":{"not-a-number":{"Kind":"Advanced"},"1":{"Kind":"Advanced"}}}""");
		KeyedDictionaryConfig<int> config = new() { Map = { [1] = new SimpleConfig { Kind = Kind.Advanced } } };

		JsonRequiredConditionallyException exception = Assert.ThrowsExactly<JsonRequiredConditionallyException>(
			() => GraphValidator.Validate(document.RootElement, config, PlainOptionsCache.Get(options), options));

		Assert.AreSequenceEqual(new List<string> { "Map.1.Tuning" }, [.. exception.MissingProperties]);
	}

	[TestMethod]
	public void KeyConverterFailureOtherThanARejectedNamePropagates()
	{
		JsonSerializerOptions options = CreateOptions();
		options.Converters.Add(new FaultingKeyConverter());
		using JsonDocument document = JsonDocument.Parse("""{"Map":{"1":{"Kind":"Advanced"}}}""");
		KeyedDictionaryConfig<FaultingKey> config = new() { Map = { [new FaultingKey(1)] = new SimpleConfig { Kind = Kind.Advanced } } };

		Assert.ThrowsExactly<KeyNotFoundException>(
			() => GraphValidator.Validate(document.RootElement, config, PlainOptionsCache.Get(options), options));
	}

	[TestMethod]
	public void DateTimeKeyedDictionaryReportsOnlyTheFailingEntry()
	{
		JsonRequiredConditionallyException exception = Assert.ThrowsExactly<JsonRequiredConditionallyException>(
			() => JsonSerializer.Deserialize<KeyedDictionaryConfig<DateTime>>(
				"""{"Map":{"2024-01-01T00:00:00":{"Kind":"Basic"},"2024-01-02T00:00:00":{"Kind":"Advanced"}}}""", CreateOptions()));

		Assert.AreSequenceEqual(new List<string> { "Map.2024-01-02T00:00:00.Tuning" }, [.. exception.MissingProperties], Microsoft.VisualStudio.TestTools.UnitTesting.SequenceOrder.InAnyOrder);
	}

	private static void AssertKeyedViolation<TKey>(string key)
		where TKey : notnull
	{
		JsonRequiredConditionallyException exception = Assert.ThrowsExactly<JsonRequiredConditionallyException>(
			() => JsonSerializer.Deserialize<KeyedDictionaryConfig<TKey>>(
				"{\"Map\":{\"" + key + "\":{\"Kind\":\"Advanced\"}}}", CreateOptions()));

		Assert.AreSequenceEqual(new List<string> { $"Map.{key}.Tuning" }, [.. exception.MissingProperties], Microsoft.VisualStudio.TestTools.UnitTesting.SequenceOrder.InAnyOrder);
	}

	[TestMethod]
	public void CyclicTypeGraphValidatesAtEveryLevel()
	{
		string json = """
			{"Kind":"Basic","Next":{"Mode":"Local","Next":{"Kind":"Advanced"}}}
			""";

		Assert.ThrowsExactly<JsonRequiredConditionallyException>(
			() => JsonSerializer.Deserialize<NodeA>(json, CreateOptions()));
	}

	[TestMethod]
	public void DeeplyNestedValidGraphDeserializes()
	{
		string json = """
			{"Kind":"Advanced","Tuning":"a","Next":{"Mode":"Remote","Endpoint":"b","Next":{"Kind":"Basic"}}}
			""";

		NodeA? node = JsonSerializer.Deserialize<NodeA>(json, CreateOptions());

		Assert.IsNotNull(node);
		Assert.AreEqual("b", node.Next!.Endpoint);
	}

	[TestMethod]
	public void SelfReferentialChildIsValidated()
	{
		Assert.ThrowsExactly<JsonRequiredConditionallyException>(
			() => JsonSerializer.Deserialize<TreeNode>(
				"""{"Kind":"Basic","Child":{"Kind":"Advanced"}}""", CreateOptions()));
	}

	[TestMethod]
	public void SelfReferentialGrandchildIsValidated()
	{
		Assert.ThrowsExactly<JsonRequiredConditionallyException>(
			() => JsonSerializer.Deserialize<TreeNode>(
				"""{"Kind":"Basic","Child":{"Kind":"Basic","Child":{"Kind":"Advanced"}}}""", CreateOptions()));
	}

	[TestMethod]
	public void ValidSelfReferentialGraphDeserializes()
	{
		TreeNode? node = JsonSerializer.Deserialize<TreeNode>(
			"""{"Kind":"Advanced","Tuning":"a","Child":{"Kind":"Advanced","Tuning":"b"}}""", CreateOptions());

		Assert.IsNotNull(node);
		Assert.AreEqual("b", node.Child!.Tuning);
	}

	[TestMethod]
	public void SelfReferenceThroughCollectionIsValidated()
	{
		JsonRequiredConditionallyException exception = Assert.ThrowsExactly<JsonRequiredConditionallyException>(
			() => JsonSerializer.Deserialize<BranchNode>(
				"""{"Kind":"Basic","Children":[{"Kind":"Basic","Children":[]},{"Kind":"Advanced","Children":[]}]}""",
				CreateOptions()));

		Assert.AreSequenceEqual(new List<string> { "Children[1].Tuning" }, [.. exception.MissingProperties], Microsoft.VisualStudio.TestTools.UnitTesting.SequenceOrder.InAnyOrder);
	}

	[TestMethod]
	public void ReorderingCollectionDoesNotMispairElementsWithItems()
	{
		// Both elements are individually valid: the Advanced one carries Tuning, the Basic one needs
		// none. Stack<T> yields them in reverse, so pairing by position checks the Advanced instance
		// against the Basic element's JSON and faults a sound payload on Items[1].Tuning.
		StackConfig? config = JsonSerializer.Deserialize<StackConfig>(
			"""{"Items":[{"Kind":"Advanced","Tuning":"x"},{"Kind":"Basic"}]}""", CreateOptions());

		Assert.IsNotNull(config);
		Assert.AreSequenceEqual(
			new List<Kind> { Kind.Basic, Kind.Advanced }, [.. config.Items.Select(item => item.Kind)], Microsoft.VisualStudio.TestTools.UnitTesting.SequenceOrder.InAnyOrder);
	}

	[TestMethod]
	public void ComparerOrderedCollectionDoesNotMispairElementsWithItems()
	{
		// SortedSet<T> yields by Rank, the reverse of payload order here. Only the Advanced element
		// carries Tuning, so a positional pairing faults the payload on Items[1].Tuning.
		SortedSetConfig? config = JsonSerializer.Deserialize<SortedSetConfig>(
			"""{"Items":[{"Rank":2,"Kind":"Advanced","Tuning":"x"},{"Rank":1,"Kind":"Basic"}]}""",
			CreateOptions());

		Assert.IsNotNull(config);
		Assert.AreSequenceEqual(
			new List<int> { 1, 2 }, [.. config.Items.Select(item => item.Rank)], Microsoft.VisualStudio.TestTools.UnitTesting.SequenceOrder.InAnyOrder);
	}

	[TestMethod]
	public void SortedImmutableListMemberDoesNotMispairElementsWithItems()
	{
		// ImmutableSortedSet<T> is an IList, but it yields by Rank, the reverse of payload order here.
		// Only the Advanced element carries Tuning, so a positional pairing faults this valid payload.
		ImmutableSortedSetConfig? config = JsonSerializer.Deserialize<ImmutableSortedSetConfig>(
			"""{"Items":[{"Rank":2,"Kind":"Advanced","Tuning":"x"},{"Rank":1,"Kind":"Basic"}]}""",
			CreateOptions());

		Assert.IsNotNull(config);
		Assert.HasCount(2, config.Items);
	}

	[TestMethod]
	public void SortedImmutableListMemberReportsTheElementThatFails()
	{
		JsonRequiredConditionallyException exception = Assert.ThrowsExactly<JsonRequiredConditionallyException>(
			() => JsonSerializer.Deserialize<ImmutableSortedSetConfig>(
				"""{"Items":[{"Rank":2,"Kind":"Advanced"},{"Rank":1,"Kind":"Basic","Tuning":"x"}]}""", CreateOptions()));

		Assert.AreSequenceEqual(new List<string> { "Items[0].Tuning" }, [.. exception.MissingProperties]);
	}

	[TestMethod]
	public void SortedImmutableListRootDoesNotMispairElementsWithItems()
	{
		System.Collections.Immutable.ImmutableSortedSet<SortableConfig>? items =
			JsonSerializer.Deserialize<System.Collections.Immutable.ImmutableSortedSet<SortableConfig>>(
				"""[{"Rank":2,"Kind":"Advanced","Tuning":"x"},{"Rank":1,"Kind":"Basic"}]""", CreateOptions());

		Assert.IsNotNull(items);
		Assert.HasCount(2, items);
	}

	[TestMethod]
	public void SortedImmutableListRootReportsTheElementThatFails()
	{
		JsonRequiredConditionallyException exception = Assert.ThrowsExactly<JsonRequiredConditionallyException>(
			() => JsonSerializer.Deserialize<System.Collections.Immutable.ImmutableSortedSet<SortableConfig>>(
				"""[{"Rank":2,"Kind":"Advanced"},{"Rank":1,"Kind":"Basic","Tuning":"x"}]""", CreateOptions()));

		Assert.AreSequenceEqual(new List<string> { "[0].Tuning" }, [.. exception.MissingProperties]);
	}

	[TestMethod]
	public void NonListCollectionMembersAreValidated()
	{
		// A member collection that is not an IList used to be skipped, so every violation inside it was
		// accepted, although the same elements are rejected at the payload root (#51).
		const string payload = """{"Items":[{"Kind":"Basic"},{"Kind":"Advanced"}]}""";
		JsonSerializerOptions options = CreateOptions();

		foreach (Action deserialize in new Action[]
		{
			() => JsonSerializer.Deserialize<HashSetConfig>(payload, options),
			() => JsonSerializer.Deserialize<QueueConfig>(payload, options),
			() => JsonSerializer.Deserialize<LinkedListConfig>(payload, options),
			() => JsonSerializer.Deserialize<SetInterfaceConfig>(payload, options),
			() => JsonSerializer.Deserialize<StackConfig>(payload, options),
		})
		{
			JsonRequiredConditionallyException exception = Assert.ThrowsExactly<JsonRequiredConditionallyException>(deserialize);
			Assert.AreSequenceEqual(new List<string> { "Items[1].Tuning" }, [.. exception.MissingProperties]);
		}
	}

	[TestMethod]
	public void ComparerOrderedCollectionReportsTheJsonIndexOfTheFailingElement()
	{
		// SortedSet<T> yields by Rank, the reverse of payload order here, so the path must come from the
		// JSON array position, not the position the set yields the instance at.
		JsonRequiredConditionallyException exception = Assert.ThrowsExactly<JsonRequiredConditionallyException>(
			() => JsonSerializer.Deserialize<SortedSetConfig>(
				"""{"Items":[{"Rank":2,"Kind":"Advanced"},{"Rank":1,"Kind":"Basic"}]}""", CreateOptions()));

		Assert.AreSequenceEqual(new List<string> { "Items[0].Tuning" }, [.. exception.MissingProperties]);
	}

	[TestMethod]
	public void NotEmptyViolationsInsideAReorderingCollectionAreReported()
	{
		JsonRequiredConditionallyException exception = Assert.ThrowsExactly<JsonRequiredConditionallyException>(
			() => JsonSerializer.Deserialize<NotEmptyStackConfig>(
				"""{"Items":[{"Name":"a"},{"Name":""}]}""", CreateOptions()));

		Assert.AreSequenceEqual(new List<string> { "Items[1].Name" }, [.. exception.EmptyProperties]);
	}

	[TestMethod]
	public void ViolationsAtDifferentDepthsAggregateIntoOneException()
	{
		JsonRequiredConditionallyException exception = Assert.ThrowsExactly<JsonRequiredConditionallyException>(
			() => JsonSerializer.Deserialize<TreeNode>(
				"""{"Kind":"Advanced","Child":{"Kind":"Advanced"}}""", CreateOptions()));

		Assert.AreSequenceEqual(new List<string> { "Tuning", "Child.Tuning" }, [.. exception.MissingProperties], Microsoft.VisualStudio.TestTools.UnitTesting.SequenceOrder.InAnyOrder);
	}

	[TestMethod]
	public void ObjectTypedMemberWithIndexerPropertyDoesNotCrash()
	{
		PayloadConfig? config = JsonSerializer.Deserialize<PayloadConfig>(
			"""{"Kind":"Basic","Payload":{"a":1}}""", CreateOptions());

		Assert.IsNotNull(config);
	}

	[TestMethod]
	public void JsonIgnoredMemberIsNotDescendedEvenWhenNameCollidesWithRealJsonProperty()
	{
		// IgnoredMemberConfig carries its own directly-decorated Tuning, so it is genuinely claimed
		// by the factory -- otherwise this test would pass identically whether or not [JsonIgnore]
		// is honoured, since the converter would never run at all. Kind=Advanced with Tuning
		// present satisfies the *real* requirement; the only way this throws is if the walk still
		// descends into the ignored "Hidden" member and validates its default value (Kind=Advanced)
		// against the "Hidden" JSON node's own (Tuning-less) content.
		IgnoredMemberConfig? config = JsonSerializer.Deserialize<IgnoredMemberConfig>(
			"""{"Kind":"Advanced","Tuning":"x","Hidden":{"Kind":"Basic"}}""", CreateOptions());

		Assert.IsNotNull(config);
		Assert.AreEqual(Kind.Advanced, config.Hidden.Kind);
	}

	[TestMethod]
	public void CaseInsensitiveOptionsValidateNestedObjects()
	{
		JsonSerializerOptions options = new()
		{
			PropertyNameCaseInsensitive = true,
			Converters = { new JsonStringEnumConverter(), new JsonRequiredConditionallyConverterFactory() },
		};

		Assert.ThrowsExactly<JsonRequiredConditionallyException>(
			() => JsonSerializer.Deserialize<OuterConfig>(
				"""{"label":"x","child":{"kind":"Advanced"}}""", options));
	}

	[TestMethod]
	public void JsonIncludedNonPublicMemberIsValidated()
	{
		const string json = """{"Public":{"Kind":"Basic"},"Secret":{"Kind":"Advanced"}}""";

		if (!SerializerCapabilities.SupportsJsonIncludeOnNonPublicProperties)
		{
			AssertLibraryDoesNotMaskTheContractRejection(
				() => JsonSerializer.Deserialize<IncludedNonPublicMemberConfig>(json, CreatePlainOptions()),
				() => JsonSerializer.Deserialize<IncludedNonPublicMemberConfig>(json, CreateOptions()));

			return;
		}

		Assert.ThrowsExactly<JsonRequiredConditionallyException>(
			() => JsonSerializer.Deserialize<IncludedNonPublicMemberConfig>(json, CreateOptions()));
	}

	[TestMethod]
	public void PublicFieldUnderDefaultOptionsIsNotValidated()
	{
		// Under default options (IncludeFields = false), System.Text.Json never writes into the
		// Child field; it keeps its initializer value (Kind=Advanced, Tuning=null). A JSON "Child"
		// node present in the payload is therefore irrelevant to it -- validating the field's
		// current value against that unrelated node would be a false positive.
		FieldHolderConfig? holder = JsonSerializer.Deserialize<FieldHolderConfig>(
			"""{"Kind":"Basic","Child":{"Kind":"Basic"}}""", CreateOptions());

		Assert.IsNotNull(holder);
		Assert.AreEqual(Kind.Advanced, holder.Child.Kind);
	}

	[TestMethod]
	public void FieldHolderUnderIncludeFieldsReportsEveryViolationWithItsPath()
	{
		JsonSerializerOptions options = CreateOptions();
		options.IncludeFields = true;

		JsonRequiredConditionallyException exception = Assert.ThrowsExactly<JsonRequiredConditionallyException>(
			() => JsonSerializer.Deserialize<TwoFieldHolder>(
				"""{"A":{"Kind":"Advanced"},"B":{"Kind":"Advanced"}}""", options));

		Assert.AreSequenceEqual(new List<string> { "A.Tuning", "B.Tuning" }, [.. exception.MissingProperties]);
	}

	[TestMethod]
	public void FieldHolderUnderIncludeFieldsReportsTheSameAsPropertyHolder()
	{
		JsonSerializerOptions options = CreateOptions();
		options.IncludeFields = true;
		const string json = /*lang=json,strict*/ """{"A":{"Kind":"Advanced"},"B":{"Kind":"Advanced"}}""";

		JsonRequiredConditionallyException fields = Assert.ThrowsExactly<JsonRequiredConditionallyException>(
			() => JsonSerializer.Deserialize<TwoFieldHolder>(json, options));
		JsonRequiredConditionallyException properties = Assert.ThrowsExactly<JsonRequiredConditionallyException>(
			() => JsonSerializer.Deserialize<TwoPropertyHolder>(json, options));

		Assert.AreSequenceEqual(properties.MissingProperties.ToList(), [.. fields.MissingProperties]);
	}

	[TestMethod]
	public void FieldHolderWithoutIncludeFieldsLeavesItsFieldsAlone()
	{
		// System.Text.Json never populates the fields here, so there is nothing to validate either.
		TwoFieldHolder? holder = JsonSerializer.Deserialize<TwoFieldHolder>(
			"""{"A":{"Kind":"Advanced"},"B":{"Kind":"Advanced"}}""", CreateOptions());

		Assert.IsNotNull(holder);
		Assert.IsNull(holder.A);
		Assert.IsNull(holder.B);
	}

	[TestMethod]
	public void GetOnlyPropertyIsNotValidated()
	{
		// A get-only property has no setter, so System.Text.Json never populates it either; it
		// keeps its initializer value. Same false-positive shape as the field case above.
		ReadOnlyPropertyConfig? holder = JsonSerializer.Deserialize<ReadOnlyPropertyConfig>(
			"""{"Kind":"Basic","ReadOnlyChild":{"Kind":"Basic"}}""", CreateOptions());

		Assert.IsNotNull(holder);
		Assert.AreEqual(Kind.Advanced, holder.ReadOnlyChild.Kind);
	}

	[TestMethod]
	public void HiddenObjectValuedMemberIsValidatedOnce()
	{
		JsonRequiredConditionallyException exception = Assert.ThrowsExactly<JsonRequiredConditionallyException>(
			() => JsonSerializer.Deserialize<HidingObjectConfig>(
				"""{"Payload":{"Kind":"Advanced"}}""", CreateOptions()));

		Assert.AreSequenceEqual(new List<string> { "Payload.Tuning" }, [.. exception.MissingProperties], Microsoft.VisualStudio.TestTools.UnitTesting.SequenceOrder.InAnyOrder);
	}

	[TestMethod]
	public void ConstructorBoundPropertyIsValidated()
	{
		// Child is populated via CtorHolder's constructor, not a setter (Set == null on its
		// JsonPropertyInfo). System.Text.Json genuinely builds it from the "Child" JSON, so its
		// Tuning requirement is real and must be caught, not silently skipped.
		Assert.ThrowsExactly<JsonRequiredConditionallyException>(
			() => JsonSerializer.Deserialize<CtorHolder>(
				"""{"Kind":"Basic","Child":{"Kind":"Advanced"}}""", CreateOptions()));
	}

	[TestMethod]
	public void ConstructorBoundPropertyAsOnlyPathToDecoratedTypeKeepsPathPrefix()
	{
		// CtorOnlyPathHolder has no directly-decorated member of its own; Child (constructor-bound)
		// is its only route to a decorated type. If constructor-bound properties were excluded from
		// eligibility's reachable-member enumeration, this container would never be claimed at all,
		// and the violation -- if caught independently by some other means -- would lose its path
		// prefix. It must be claimed, walked, and the prefix must survive.
		JsonRequiredConditionallyException exception = Assert.ThrowsExactly<JsonRequiredConditionallyException>(
			() => JsonSerializer.Deserialize<CtorOnlyPathHolder>(
				"""{"Child":{"Kind":"Advanced"}}""", CreateOptions()));

		Assert.AreSequenceEqual(new List<string> { "Child.Tuning" }, [.. exception.MissingProperties], Microsoft.VisualStudio.TestTools.UnitTesting.SequenceOrder.InAnyOrder);
	}

	[TestMethod]
	public void InternalJsonIncludedDecoratedMemberIsClaimedAndValidated()
	{
		// InternalDecoratedMemberConfig's only decorated member is internal, made visible to
		// System.Text.Json via [JsonInclude]. Rule compilation and eligibility must both see it via
		// the same JsonTypeInfo-based member model the walk uses, not raw Public|Instance
		// reflection, or this type would never be claimed and would deserialize with no validation.
		const string json = """{"Kind":"Advanced"}""";

		if (!SerializerCapabilities.SupportsJsonIncludeOnNonPublicProperties)
		{
			AssertLibraryDoesNotMaskTheContractRejection(
				() => JsonSerializer.Deserialize<InternalDecoratedMemberConfig>(json, CreatePlainOptions()),
				() => JsonSerializer.Deserialize<InternalDecoratedMemberConfig>(json, CreateOptions()));

			return;
		}

		Assert.ThrowsExactly<JsonRequiredConditionallyException>(
			() => JsonSerializer.Deserialize<InternalDecoratedMemberConfig>(json, CreateOptions()));
	}

	/// <summary>
	/// Asserts that registering this library changes nothing about a type System.Text.Json itself
	/// refuses to build a contract for.
	/// </summary>
	/// <param name="withoutFactory">Deserialization through options that do not carry the factory.</param>
	/// <param name="withFactory">The same deserialization through options that do.</param>
	/// <remarks>
	/// This is the assertion that carries the weight on System.Text.Json 7, where <c>[JsonInclude]</c>
	/// on a non-public property is rejected while the contract is built -- before any converter is
	/// consulted. The scenario the caller wanted to test does not exist on that framework, but the
	/// library still owes it not to swallow, wrap or alter the serializer's own error, and that is
	/// what is checked here.
	/// </remarks>
	private static void AssertLibraryDoesNotMaskTheContractRejection(Action withoutFactory, Action withFactory)
	{
		InvalidOperationException direct = Assert.ThrowsExactly<InvalidOperationException>(withoutFactory);
		InvalidOperationException claimed = Assert.ThrowsExactly<InvalidOperationException>(withFactory);

		Assert.AreEqual(direct.Message, claimed.Message);
		Assert.Contains("JsonIncludeAttribute", claimed.Message);
	}

	[TestMethod]
	public void JsonConstructorPreferredOverConvenienceConstructorLeavesPropertyUntouched()
	{
		// A naive "does any public constructor have a same-named parameter" check would wrongly
		// treat Child as constructor-bound because of the convenience overload -- even though
		// System.Text.Json actually uses the [JsonConstructor]-marked parameterless constructor,
		// which never touches Child at all. Kind=Basic keeps the top-level Tuning requirement out
		// of the way, isolating the assertion to Child's own (false) requirement.
		JsonConstructorPreferredHolder? holder = JsonSerializer.Deserialize<JsonConstructorPreferredHolder>(
			"""{"Kind":"Basic","Child":{"Kind":"Basic"}}""", CreateOptions());

		Assert.IsNotNull(holder);
		Assert.AreEqual(Kind.Advanced, holder.Child.Kind);
	}

	[TestMethod]
	public void ParameterlessConstructorPreferredOverConvenienceConstructorLeavesPropertyUntouched()
	{
		// Same shape as above, but relying on System.Text.Json's default preference for a public
		// parameterless constructor rather than an explicit [JsonConstructor].
		ParameterlessPreferredHolder? holder = JsonSerializer.Deserialize<ParameterlessPreferredHolder>(
			"""{"Kind":"Basic","Child":{"Kind":"Basic"}}""", CreateOptions());

		Assert.IsNotNull(holder);
		Assert.AreEqual(Kind.Advanced, holder.Child.Kind);
	}

	[TestMethod]
	public void EmptyMemberInsideANestedObjectReportsADottedPath()
	{
		JsonRequiredConditionallyException exception = Assert.ThrowsExactly<JsonRequiredConditionallyException>(
			() => JsonSerializer.Deserialize<NotEmptyHolder>(
				/*lang=json,strict*/ """{"Child":{"Name":""}}""", CreateOptions()));

		Assert.AreSequenceEqual(new List<string> { "Child.Name" }, [.. exception.EmptyProperties]);
	}

	[TestMethod]
	public void EmptyMemberInsideASequenceReportsAnIndexedPath()
	{
		JsonRequiredConditionallyException exception = Assert.ThrowsExactly<JsonRequiredConditionallyException>(
			() => JsonSerializer.Deserialize<NotEmptySequenceHolder>(
				/*lang=json,strict*/ """{"Children":[{"Name":"ok"},{"Name":""}]}""", CreateOptions()));

		Assert.AreSequenceEqual(new List<string> { "Children[1].Name" }, [.. exception.EmptyProperties]);
	}

	[TestMethod]
	public void EmptyMemberInsideADictionaryReportsAKeyedPath()
	{
		JsonRequiredConditionallyException exception = Assert.ThrowsExactly<JsonRequiredConditionallyException>(
			() => JsonSerializer.Deserialize<NotEmptyDictionaryHolder>(
				/*lang=json,strict*/ """{"Lookup":{"a":{"Name":""}}}""", CreateOptions()));

		Assert.AreSequenceEqual(new List<string> { "Lookup.a.Name" }, [.. exception.EmptyProperties]);
	}

	[TestMethod]
	public void EveryEmptyMemberInASequenceIsReportedInOnePass()
	{
		JsonRequiredConditionallyException exception = Assert.ThrowsExactly<JsonRequiredConditionallyException>(
			() => JsonSerializer.Deserialize<NotEmptySequenceHolder>(
				/*lang=json,strict*/ """{"Children":[{"Name":""},{"Name":""}]}""", CreateOptions()));

		Assert.AreSequenceEqual(
			new List<string> { "Children[0].Name", "Children[1].Name" }, [.. exception.EmptyProperties]);
	}

	[TestMethod]
	public void MissingAndEmptyViolationsAreCollectedTogether()
	{
		JsonRequiredConditionallyException exception = Assert.ThrowsExactly<JsonRequiredConditionallyException>(
			() => JsonSerializer.Deserialize<NotEmptySequenceHolder>(
				/*lang=json,strict*/ """{"Children":[{},{"Name":""}]}""", CreateOptions()));

		Assert.AreSequenceEqual(new List<string> { "Children[0].Name" }, [.. exception.MissingProperties]);
		Assert.AreSequenceEqual(new List<string> { "Children[1].Name" }, [.. exception.EmptyProperties]);
	}

	[TestMethod]
	public void PropertyLevelConverterMemberIsNotWalked()
	{
		const string json = /*lang=json,strict*/ """{"Child":{"k":"Advanced","t":"fast"}}""";

		PropertyConverterHolder? holder = JsonSerializer.Deserialize<PropertyConverterHolder>(json, CreateOptions());

		Assert.IsNotNull(holder);
		Assert.AreEqual(Kind.Advanced, holder.Child!.Kind);
		Assert.AreEqual("fast", holder.Child.Tuning);
	}

	[TestMethod]
	public void PropertyLevelConverterListMemberIsNotWalked()
	{
		const string json = /*lang=json,strict*/ """{"Children":[{"k":"Basic"},{"k":"Advanced","t":"fast"}]}""";

		PropertyConverterListHolder? holder = JsonSerializer.Deserialize<PropertyConverterListHolder>(json, CreateOptions());

		Assert.IsNotNull(holder);
		Assert.IsNotNull(holder.Children);
		Assert.HasCount(2, holder.Children);
		Assert.AreEqual("fast", holder.Children[1].Tuning);
	}

	[TestMethod]
	public void PropertyLevelConverterDoesNotStopValidationOfOtherMembers()
	{
		const string json = /*lang=json,strict*/ """{"Compact":{"k":"Advanced","t":"fast"},"Plain":{"Kind":"Advanced"}}""";

		JsonRequiredConditionallyException exception = Assert.ThrowsExactly<JsonRequiredConditionallyException>(
			() => JsonSerializer.Deserialize<PropertyConverterMixedHolder>(json, CreateOptions()));

		Assert.AreSequenceEqual(new List<string> { "Plain.Tuning" }, [.. exception.MissingProperties]);
	}
}
