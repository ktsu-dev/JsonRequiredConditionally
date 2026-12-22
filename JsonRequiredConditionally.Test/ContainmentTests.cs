// Copyright (c) 2023-2026 ktsu-dev contributors

namespace ktsu.JsonRequiredConditionally.Tests;

using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

/// <summary>
/// Covers the serializer features this library cannot model, which it must either refuse to claim
/// (so the feature keeps working) or reject loudly (so nothing is silently wrong).
/// </summary>
[TestClass]
public class ContainmentTests
{
	private static JsonSerializerOptions CreateOptions() =>
		new() { Converters = { new JsonStringEnumConverter(), new JsonRequiredConditionallyConverterFactory() } };

	[TestMethod]
	public void PolymorphicHierarchyWithDecoratedDerivedTypeSerializes()
	{
		ShapeBase shape = new DecoratedShape { Label = "a", Kind = Kind.Advanced, Tuning = "fast" };

		string json = JsonSerializer.Serialize(shape, CreateOptions());

		Assert.Contains("decorated", json);
	}

	[TestMethod]
	public void PolymorphicHierarchyWithDecoratedDerivedTypeDeserializes()
	{
		ShapeBase? shape = JsonSerializer.Deserialize<ShapeBase>(
			"""{"$type":"decorated","Label":"a","Kind":"Advanced","Tuning":"fast"}""", CreateOptions());

		Assert.IsInstanceOfType<DecoratedShape>(shape);
		Assert.AreEqual("fast", ((DecoratedShape)shape).Tuning);
	}

	[TestMethod]
	public void PolymorphicTypesAreNotClaimedByTheFactory()
	{
		JsonRequiredConditionallyConverterFactory factory = new();

		Assert.IsFalse(factory.CanConvert(typeof(ShapeBase)));
		Assert.IsFalse(factory.CanConvert(typeof(DecoratedShape)));
	}

	[TestMethod]
	public void PolymorphicCollectionIsNotClaimedByTheFactory()
	{
		JsonRequiredConditionallyConverterFactory factory = new();

		Assert.IsFalse(factory.CanConvert(typeof(PolymorphicConfigList)));
		Assert.IsFalse(factory.CanConvert(typeof(SpecialConfigList)));
		Assert.IsFalse(factory.CanConvert(typeof(List<PolymorphicConfigList>)));
	}

	[TestMethod]
	public void PolymorphicCollectionOfDecoratedItemsDeserializes()
	{
		PolymorphicConfigList? value = JsonSerializer.Deserialize<PolymorphicConfigList>(
			"""{"$type":"special","$values":[{"Kind":"Advanced","Tuning":"fast"}]}""", CreateOptions());

		Assert.IsInstanceOfType<SpecialConfigList>(value);
		Assert.HasCount(1, value);
		Assert.AreEqual("fast", value[0].Tuning);
	}

	[TestMethod]
	public void PolymorphicCollectionOfDecoratedItemsSerializes()
	{
		PolymorphicConfigList value = new SpecialConfigList { new() { Kind = Kind.Advanced, Tuning = "fast" } };

		string json = JsonSerializer.Serialize(value, CreateOptions());

		Assert.AreEqual("""{"$type":"special","$values":[{"Kind":"Advanced","Tuning":"fast"}]}""", json);
	}

	[TestMethod]
	public void DecoratedItemInPolymorphicCollectionIsStillValidatedOnItsOwn()
	{
		// The collection is left unclaimed, so each decorated element is claimed on its own: the
		// violation is still caught, but without the element's index, and only the first is reported.
		JsonRequiredConditionallyException exception = Assert.ThrowsExactly<JsonRequiredConditionallyException>(
			() => JsonSerializer.Deserialize<PolymorphicConfigList>(
				"""{"$type":"special","$values":[{"Kind":"Basic"},{"Kind":"Advanced"}]}""", CreateOptions()));

		Assert.AreSequenceEqual(new List<string> { "Tuning" }, [.. exception.MissingProperties], Microsoft.VisualStudio.TestTools.UnitTesting.SequenceOrder.InAnyOrder);
	}

	[TestMethod]
	public void DecoratedNonPolymorphicTypeNestedInPolymorphicHolderIsStillValidated()
	{
		JsonRequiredConditionallyException exception = Assert.ThrowsExactly<JsonRequiredConditionallyException>(
			() => JsonSerializer.Deserialize<HolderShapeBase>(
				"""{"$type":"holder","Label":"a","Child":{"Kind":"Advanced"}}""", CreateOptions()));

		Assert.AreSequenceEqual(new List<string> { "Tuning" }, [.. exception.MissingProperties], Microsoft.VisualStudio.TestTools.UnitTesting.SequenceOrder.InAnyOrder);
	}

	[TestMethod]
	public void PopulateObjectCreationHandlingThrowsNamingThisLibrary()
	{
		JsonSerializerOptions options = CreateOptions();

		if (!TrySetPreferredObjectCreationHandlingToPopulate(options))
		{
			Assert.Inconclusive(
				"JsonSerializerOptions.PreferredObjectCreationHandling does not exist in this target framework's System.Text.Json, so the unsupported configuration it guards cannot be expressed here.");
			return;
		}

		NotSupportedException exception = Assert.ThrowsExactly<NotSupportedException>(
			() => JsonSerializer.Deserialize<SimpleConfig>("""{"Kind":"Basic"}""", options));

		Assert.Contains("ktsu.JsonRequiredConditionally", exception.Message);
		Assert.Contains("Populate", exception.Message);
	}

	[TestMethod]
	public void ReferenceHandlerThrowsNamingThisLibrary()
	{
		JsonSerializerOptions options = new()
		{
			ReferenceHandler = ReferenceHandler.Preserve,
			Converters = { new JsonStringEnumConverter(), new JsonRequiredConditionallyConverterFactory() },
		};

		NotSupportedException exception = Assert.ThrowsExactly<NotSupportedException>(
			() => JsonSerializer.Deserialize<SimpleConfig>("""{"Kind":"Basic"}""", options));

		Assert.Contains("ktsu.JsonRequiredConditionally", exception.Message);
		Assert.Contains("ReferenceHandler", exception.Message);
	}

	private static JsonSerializerOptions IgnoreCyclesOptions() => new()
	{
		ReferenceHandler = ReferenceHandler.IgnoreCycles,
		Converters = { new JsonStringEnumConverter(), new JsonRequiredConditionallyConverterFactory() },
	};

	[TestMethod]
	public void IgnoreCyclesDeserializesAValidPayload()
	{
		OuterConfig? outer = JsonSerializer.Deserialize<OuterConfig>(
			"""{"Child":{"Kind":"Advanced","Tuning":"x"}}""", IgnoreCyclesOptions());

		Assert.AreEqual("x", outer?.Child?.Tuning);
	}

	[TestMethod]
	public void IgnoreCyclesReportsViolationsWithTheirPaths()
	{
		JsonRequiredConditionallyException exception = Assert.ThrowsExactly<JsonRequiredConditionallyException>(
			() => JsonSerializer.Deserialize<OuterConfig>("""{"Child":{"Kind":"Advanced"}}""", IgnoreCyclesOptions()));

		Assert.AreSequenceEqual(new List<string> { "Child.Tuning" }, [.. exception.MissingProperties]);
	}

	[TestMethod]
	public void IgnoreCyclesSerializesACyclicGraphThroughAClaimedType()
	{
		CyclicDecoratedConfig config = new() { Kind = Kind.Advanced, Tuning = "x" };
		config.Next = config;

		string json = JsonSerializer.Serialize(config, IgnoreCyclesOptions());

		Assert.AreEqual(/*lang=json,strict*/ """{"Kind":"Advanced","Tuning":"x","Next":null}""", json);
	}

	[TestMethod]
	public void ReferenceHandlerThrowsOnSerializationToo()
	{
		JsonSerializerOptions options = new()
		{
			ReferenceHandler = ReferenceHandler.Preserve,
			Converters = { new JsonRequiredConditionallyConverterFactory() },
		};

		Assert.ThrowsExactly<NotSupportedException>(
			() => JsonSerializer.Serialize(new SimpleConfig { Kind = Kind.Basic }, options));
	}

	[TestMethod]
	public void ReferenceHandlerThrowsForTypeClaimedOnlyByTheNotEmptyAttribute()
	{
		JsonSerializerOptions options = new()
		{
			ReferenceHandler = ReferenceHandler.Preserve,
			Converters = { new JsonRequiredConditionallyConverterFactory() },
		};

		NotSupportedException exception = Assert.ThrowsExactly<NotSupportedException>(
			() => JsonSerializer.Deserialize<NotEmptyStringConfig>("""{"Name":"a"}""", options));

		Assert.Contains("ktsu.JsonRequiredConditionally", exception.Message);
		Assert.Contains("ReferenceHandler", exception.Message);
	}

	[TestMethod]
	public void ReferenceHandlerThrowsOnSerializationTooForTypeClaimedOnlyByTheNotEmptyAttribute()
	{
		JsonSerializerOptions options = new()
		{
			ReferenceHandler = ReferenceHandler.Preserve,
			Converters = { new JsonRequiredConditionallyConverterFactory() },
		};

		Assert.ThrowsExactly<NotSupportedException>(
			() => JsonSerializer.Serialize(new NotEmptyStringConfig { Name = "a" }, options));
	}

	[TestMethod]
	public void TypeLevelConverterAttributeThrowsNamingThisLibraryOnDeserialization()
	{
		NotSupportedException exception = Assert.ThrowsExactly<NotSupportedException>(
			() => JsonSerializer.Deserialize<AttributeRegisteredConfig>("""{"Kind":1,"Tuning":"t"}"""));

		Assert.Contains("ktsu.JsonRequiredConditionally", exception.Message);
		Assert.Contains("[JsonConverter]", exception.Message);
	}

	[TestMethod]
	public void TypeLevelConverterAttributeThrowsNamingThisLibraryOnSerialization()
	{
		NotSupportedException exception = Assert.ThrowsExactly<NotSupportedException>(
			() => JsonSerializer.Serialize(new AttributeRegisteredConfig { Kind = Kind.Basic }));

		Assert.Contains("ktsu.JsonRequiredConditionally", exception.Message);
		Assert.Contains("[JsonConverter]", exception.Message);
	}

	[TestMethod]
	public void TypeLevelConverterAttributeThrowsEvenWhenTheFactoryIsAlsoInConverters()
	{
		JsonSerializerOptions options = CreateOptions();

		Assert.ThrowsExactly<NotSupportedException>(
			() => JsonSerializer.Deserialize<AttributeRegisteredConfig>("""{"Kind":"Advanced","Tuning":"t"}""", options));
		Assert.ThrowsExactly<NotSupportedException>(
			() => JsonSerializer.Serialize(new AttributeRegisteredConfig { Kind = Kind.Basic }, options));
	}

	[TestMethod]
	public void TypeLevelConverterAttributeReachedThroughAHolderThrows()
	{
		JsonSerializerOptions options = CreateOptions();

		Assert.ThrowsExactly<NotSupportedException>(
			() => JsonSerializer.Deserialize<AttributeRegisteredHolder>("""{"Child":{"Kind":"Advanced","Tuning":"t"}}""", options));
		Assert.ThrowsExactly<NotSupportedException>(
			() => JsonSerializer.Serialize(new AttributeRegisteredHolder { Child = new() }, options));
	}

	[TestMethod]
	public void PopulateObjectCreationHandlingThrowsForTypeClaimedOnlyByTheNotEmptyAttribute()
	{
		JsonSerializerOptions options = new() { Converters = { new JsonRequiredConditionallyConverterFactory() } };

		if (!TrySetPreferredObjectCreationHandlingToPopulate(options))
		{
			Assert.Inconclusive(PopulateUnavailable);
			return;
		}

		NotSupportedException exception = Assert.ThrowsExactly<NotSupportedException>(
			() => JsonSerializer.Deserialize<NotEmptyStringConfig>("""{"Name":"a"}""", options));

		Assert.Contains("ktsu.JsonRequiredConditionally", exception.Message);
		Assert.Contains("Populate", exception.Message);
	}

	[TestMethod]
	public void OptionsLevelPopulateDoesNotBreakSerialization()
	{
		JsonSerializerOptions options = CreateOptions();

		if (!TrySetPreferredObjectCreationHandlingToPopulate(options))
		{
			Assert.Inconclusive(PopulateUnavailable);
			return;
		}

		string json = JsonSerializer.Serialize(new SimpleConfig { Kind = Kind.Basic, Tuning = "x" }, options);

		Assert.Contains("\"Tuning\":\"x\"", json);
	}

	[TestMethod]
	public void TypeLevelPopulateThrowsNamingThisLibrary()
	{
		if (!TryCreateTypeLevelPopulateOptions(out JsonSerializerOptions options))
		{
			Assert.Inconclusive(PopulateUnavailable);
			return;
		}

		NotSupportedException exception = Assert.ThrowsExactly<NotSupportedException>(
			() => JsonSerializer.Deserialize<PopulateGuardHolder>("""{"Kind":"Basic"}""", options));

		Assert.Contains("ktsu.JsonRequiredConditionally", exception.Message);
		Assert.Contains("Populate", exception.Message);
		Assert.Contains("type-level", exception.Message);
	}

	[TestMethod]
	public void TypeLevelPopulateThrowsOnSerializationToo()
	{
		if (!TryCreateTypeLevelPopulateOptions(out JsonSerializerOptions options))
		{
			Assert.Inconclusive(PopulateUnavailable);
			return;
		}

		// Unlike the options-level and property-level routes, this one cannot spare the write path:
		// claiming the type makes its JsonTypeInfoKind None, and System.Text.Json then refuses to
		// apply the type-level attribute at all, in either direction. Throwing first is what
		// replaces its "Invalid JsonTypeInfo operation for JsonTypeInfoKind 'None'" with an
		// explanation.
		NotSupportedException exception = Assert.ThrowsExactly<NotSupportedException>(
			() => JsonSerializer.Serialize(new PopulateGuardHolder(), options));

		Assert.Contains("ktsu.JsonRequiredConditionally", exception.Message);
	}

	[TestMethod]
	public void PropertyLevelPopulateThrowsNamingThisLibrary()
	{
		if (!TryCreatePropertyLevelPopulateOptions(out JsonSerializerOptions options))
		{
			Assert.Inconclusive(PopulateUnavailable);
			return;
		}

		NotSupportedException exception = Assert.ThrowsExactly<NotSupportedException>(
			() => JsonSerializer.Deserialize<PopulateGuardHolder>("""{"Kind":"Basic"}""", options));

		Assert.Contains("ktsu.JsonRequiredConditionally", exception.Message);
		Assert.Contains("property-level", exception.Message);
	}

	[TestMethod]
	public void PropertyLevelPopulateDoesNotBreakSerialization()
	{
		if (!TryCreatePropertyLevelPopulateOptions(out JsonSerializerOptions options))
		{
			Assert.Inconclusive(PopulateUnavailable);
			return;
		}

		string json = JsonSerializer.Serialize(new PopulateGuardHolder { Kind = Kind.Basic, Tuning = "x" }, options);

		Assert.Contains("\"Tuning\":\"x\"", json);
	}

	[TestMethod]
	public void GetOnlyPropertyCountsAsPopulatedWhenItsDeclaringTypePrefersPopulate()
	{
		PropertyInfo? preferred = typeof(JsonTypeInfo).GetProperty("PreferredPropertyObjectCreationHandling");

		if (preferred is null)
		{
			Assert.Inconclusive(PopulateUnavailable);
			return;
		}

		JsonTypeInfo plain = new DefaultJsonTypeInfoResolver()
			.GetTypeInfo(typeof(GetOnlyChildHolder), new JsonSerializerOptions());
		JsonPropertyInfo child = plain.Properties.Single(property => property.Name == nameof(GetOnlyChildHolder.Child));

		// Without Populate the get-only property is not something deserialization reaches...
		Assert.IsFalse(RequirementRuleCompiler.IsPopulatedByDeserialization(plain, child));

		JsonTypeInfo populating = new DefaultJsonTypeInfoResolver()
			.GetTypeInfo(typeof(GetOnlyChildHolder), new JsonSerializerOptions());
		preferred.SetValue(populating, ParsePopulate(preferred));
		JsonPropertyInfo populatingChild =
			populating.Properties.Single(property => property.Name == nameof(GetOnlyChildHolder.Child));

		// ...but with it, System.Text.Json fills the instance the getter returns, so it is.
		Assert.IsTrue(RequirementRuleCompiler.IsPopulatedByDeserialization(populating, populatingChild));
	}

	private const string PopulateUnavailable =
		"JsonObjectCreationHandling does not exist in this target framework's System.Text.Json, so the unsupported configuration it guards cannot be expressed here.";

	/// <summary>
	/// Parses the <c>Populate</c> member of whatever <c>JsonObjectCreationHandling</c> enum this
	/// framework exposes, unwrapping the nullable the contract properties declare.
	/// </summary>
	/// <param name="property">The reflectively-resolved contract property.</param>
	/// <returns>The boxed <c>Populate</c> enum value.</returns>
	private static object ParsePopulate(PropertyInfo property) =>
		Enum.Parse(Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType, "Populate");

	[TestMethod]
	public void TypeLevelNumberHandlingThrowsNamingThisLibraryOnDeserialization()
	{
		NotSupportedException exception = Assert.ThrowsExactly<NotSupportedException>(
			() => JsonSerializer.Deserialize<NumberHandlingConfig>("""{"Kind":"Basic","Port":"8080"}""", CreateOptions()));

		AssertNamesTypeLevelAttribute(exception, "JsonNumberHandling", "NumberHandling");
	}

	[TestMethod]
	public void TypeLevelNumberHandlingThrowsNamingThisLibraryOnSerialization()
	{
		NotSupportedException exception = Assert.ThrowsExactly<NotSupportedException>(
			() => JsonSerializer.Serialize(new NumberHandlingConfig { Port = 1 }, CreateOptions()));

		AssertNamesTypeLevelAttribute(exception, "JsonNumberHandling", "NumberHandling");
	}

	[TestMethod]
	public void TypeLevelUnmappedMemberHandlingThrowsNamingThisLibraryOnDeserialization()
	{
		NotSupportedException exception = Assert.ThrowsExactly<NotSupportedException>(
			() => JsonSerializer.Deserialize<UnmappedMemberHandlingConfig>("""{"Kind":"Basic"}""", CreateOptions()));

		AssertNamesTypeLevelAttribute(exception, "JsonUnmappedMemberHandling", "UnmappedMemberHandling");
	}

	[TestMethod]
	public void TypeLevelUnmappedMemberHandlingThrowsNamingThisLibraryOnSerialization()
	{
		NotSupportedException exception = Assert.ThrowsExactly<NotSupportedException>(
			() => JsonSerializer.Serialize(new UnmappedMemberHandlingConfig(), CreateOptions()));

		AssertNamesTypeLevelAttribute(exception, "JsonUnmappedMemberHandling", "UnmappedMemberHandling");
	}

	[TestMethod]
	public void TypeLevelNumberAndUnmappedHandlingStillWorkUnderAClaimedHolder()
	{
		// The holder materializes its subtree through the factory-free clone, which applies both
		// attributes, so the nested shape works and is validated today. The guard must not break it.
		NestedTypeLevelHandlingHolder? holder = JsonSerializer.Deserialize<NestedTypeLevelHandlingHolder>(
			"""{"Numbers":{"Kind":"Basic","Port":"8080"},"Unmapped":{"Kind":"Basic"}}""", CreateOptions());

		Assert.IsNotNull(holder);
		Assert.AreEqual(8080, holder.Numbers.Port);

		JsonRequiredConditionallyException missing = Assert.ThrowsExactly<JsonRequiredConditionallyException>(
			() => JsonSerializer.Deserialize<NestedTypeLevelHandlingHolder>(
				"""{"Numbers":{"Kind":"Advanced","Port":"1"},"Unmapped":{"Kind":"Basic"}}""", CreateOptions()));

		Assert.AreSequenceEqual(new List<string> { "Numbers.Tuning" }, [.. missing.MissingProperties]);

		Assert.Throws<JsonException>(
			() => JsonSerializer.Deserialize<NestedTypeLevelHandlingHolder>(
				"""{"Numbers":{"Kind":"Basic","Port":1},"Unmapped":{"Kind":"Basic","Extra":1}}""", CreateOptions()));
	}

	private static void AssertNamesTypeLevelAttribute(NotSupportedException exception, string attributeName, string optionName)
	{
		Assert.Contains("ktsu.JsonRequiredConditionally", exception.Message);
		Assert.Contains($"type-level [{attributeName}]", exception.Message);
		Assert.Contains($"JsonSerializerOptions.{optionName}", exception.Message);
	}

	/// <summary>
	/// Builds options whose resolver marks <see cref="PopulateGuardHolder"/> itself as preferring
	/// <c>Populate</c>, standing in for a type-level <c>[JsonObjectCreationHandling]</c>.
	/// </summary>
	/// <param name="options">The configured options, when this framework supports the feature.</param>
	/// <returns>True when the feature exists on this framework.</returns>
	private static bool TryCreateTypeLevelPopulateOptions(out JsonSerializerOptions options)
	{
		PropertyInfo? preferred = typeof(JsonTypeInfo).GetProperty("PreferredPropertyObjectCreationHandling");

		if (preferred is null)
		{
			options = new JsonSerializerOptions();
			return false;
		}

		object populate = ParsePopulate(preferred);
		DefaultJsonTypeInfoResolver resolver = new();

		// Kind is None for a type the factory has claimed, and System.Text.Json refuses the
		// assignment there -- which is precisely the breakage the guard exists to pre-empt, so the
		// modifier leaves that contract alone and lets the guard speak first.
		resolver.Modifiers.Add(info =>
		{
			if (info.Type == typeof(PopulateGuardHolder) && info.Kind != JsonTypeInfoKind.None)
			{
				preferred.SetValue(info, populate);
			}
		});

		options = BuildOptions(resolver);

		return true;
	}

	/// <summary>
	/// Builds options whose resolver marks <see cref="PopulateGuardHolder.Child"/> as preferring
	/// <c>Populate</c>, standing in for a property-level <c>[JsonObjectCreationHandling]</c>.
	/// </summary>
	/// <param name="options">The configured options, when this framework supports the feature.</param>
	/// <returns>True when the feature exists on this framework.</returns>
	private static bool TryCreatePropertyLevelPopulateOptions(out JsonSerializerOptions options)
	{
		PropertyInfo? handling = typeof(JsonPropertyInfo).GetProperty("ObjectCreationHandling");

		if (handling is null)
		{
			options = new JsonSerializerOptions();
			return false;
		}

		object populate = ParsePopulate(handling);
		DefaultJsonTypeInfoResolver resolver = new();

		resolver.Modifiers.Add(info =>
		{
			if (info.Type != typeof(PopulateGuardHolder))
			{
				return;
			}

			foreach (JsonPropertyInfo property in info.Properties)
			{
				if (property.Name == nameof(PopulateGuardHolder.Child))
				{
					handling.SetValue(property, populate);
				}
			}
		});

		options = BuildOptions(resolver);

		return true;
	}

	private static JsonSerializerOptions BuildOptions(DefaultJsonTypeInfoResolver resolver) =>
		new()
		{
			TypeInfoResolver = resolver,
			Converters = { new JsonStringEnumConverter(), new JsonRequiredConditionallyConverterFactory() },
		};

	/// <summary>
	/// Sets <c>PreferredObjectCreationHandling</c> reflectively, because the property was introduced
	/// after net7.0's in-box System.Text.Json and this test project is compiled once against every
	/// target framework in the matrix.
	/// </summary>
	/// <param name="options">The options to configure.</param>
	/// <returns>True when the property exists on this framework and was set.</returns>
	private static bool TrySetPreferredObjectCreationHandlingToPopulate(JsonSerializerOptions options)
	{
		PropertyInfo? property = typeof(JsonSerializerOptions).GetProperty("PreferredObjectCreationHandling");

		if (property is null || !property.CanWrite)
		{
			return false;
		}

		property.SetValue(options, Enum.Parse(property.PropertyType, "Populate"));

		return true;
	}

	[TestMethod]
	public void SetOnlyChildOfClaimedHolderIsRefusedOnRead()
	{
		// The walk can't read a set-only property back, so the child's rules went unchecked and
		// {"Child":{"Kind":1}} was accepted without its Tuning (#123).
		NotSupportedException exception = Assert.ThrowsExactly<NotSupportedException>(
			() => JsonSerializer.Deserialize<SetOnlyChildHolder>("""{"Kind":"Basic","Child":{"Kind":"Advanced"}}""", CreateOptions()));

		Assert.Contains($"{nameof(SetOnlyChildHolder)}.{nameof(SetOnlyChildHolder.Child)}", exception.Message);
	}

	[TestMethod]
	public void SetOnlyCollectionOfClaimedHolderIsRefusedOnRead()
	{
		NotSupportedException exception = Assert.ThrowsExactly<NotSupportedException>(
			() => JsonSerializer.Deserialize<SetOnlyListHolder>("""{"Kind":"Basic","Items":[{"Kind":"Advanced"}]}""", CreateOptions()));

		Assert.Contains($"{nameof(SetOnlyListHolder)}.Items", exception.Message);
	}

	[TestMethod]
	public void SetOnlyChildOfNestedHolderIsRefusedOnRead()
	{
		// The inner holder is not claimed itself, but its claimed parent materializes it factory-free,
		// so its set-only child would go unchecked just the same.
		NotSupportedException exception = Assert.ThrowsExactly<NotSupportedException>(
			() => JsonSerializer.Deserialize<NestedSetOnlyChildHolder>("""{"Kind":"Basic","Inner":{"Child":{"Kind":"Advanced"}}}""", CreateOptions()));

		Assert.Contains($"{nameof(UnclaimedSetOnlyChildHolder)}.{nameof(UnclaimedSetOnlyChildHolder.Child)}", exception.Message);
	}

	[TestMethod]
	public void SetOnlyChildOfUnclaimedHolderIsStillValidated()
	{
		// The holder is not claimed, so the child's own converter runs and reports the violation.
		JsonRequiredConditionallyException exception = Assert.ThrowsExactly<JsonRequiredConditionallyException>(
			() => JsonSerializer.Deserialize<UnclaimedSetOnlyChildHolder>("""{"Child":{"Kind":"Advanced"}}""", CreateOptions()));

		Assert.AreSequenceEqual(new List<string> { "Tuning" }, [.. exception.MissingProperties], Microsoft.VisualStudio.TestTools.UnitTesting.SequenceOrder.InAnyOrder);
	}

	[TestMethod]
	public void SetOnlyMemberReachingNoRuleStaysSupported()
	{
		SetOnlyPlainMemberHolder? holder = JsonSerializer.Deserialize<SetOnlyPlainMemberHolder>(
			"""{"Kind":"Basic","Note":"n"}""", CreateOptions());

		Assert.IsNotNull(holder);
		Assert.AreEqual("n", holder.Stored);
	}

	[TestMethod]
	public void SetOnlyChildOfClaimedHolderStillSerializes()
	{
		// A set-only property is never written, so the refusal is confined to reading.
		string json = JsonSerializer.Serialize(new SetOnlyChildHolder { Kind = Kind.Basic }, CreateOptions());

		Assert.Contains("Basic", json);
	}
}

/// <summary>A decorated type carrying a type-level <see cref="JsonNumberHandlingAttribute"/>.</summary>
[JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)]
public sealed class NumberHandlingConfig
{
	/// <summary>Gets or sets the kind.</summary>
	public Kind Kind { get; set; }

	/// <summary>Gets or sets the port.</summary>
	public int Port { get; set; }

	/// <summary>Gets or sets the tuning.</summary>
	[JsonRequiredIfSiblingIs(nameof(Kind), Kind.Advanced)]
	public string? Tuning { get; set; }
}

/// <summary>A decorated type carrying a type-level <see cref="JsonUnmappedMemberHandlingAttribute"/>.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class UnmappedMemberHandlingConfig
{
	/// <summary>Gets or sets the kind.</summary>
	public Kind Kind { get; set; }

	/// <summary>Gets or sets the tuning.</summary>
	[JsonRequiredIfSiblingIs(nameof(Kind), Kind.Advanced)]
	public string? Tuning { get; set; }
}

/// <summary>Holds both type-level-handling types as members, so it is the type that gets claimed.</summary>
public sealed class NestedTypeLevelHandlingHolder
{
	/// <summary>Gets or sets the number-handling child.</summary>
	public NumberHandlingConfig Numbers { get; set; } = new();

	/// <summary>Gets or sets the unmapped-member-handling child.</summary>
	public UnmappedMemberHandlingConfig Unmapped { get; set; } = new();
}
