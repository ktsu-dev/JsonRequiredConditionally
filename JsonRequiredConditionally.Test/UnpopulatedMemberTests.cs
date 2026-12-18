// Copyright (c) 2023-2026 ktsu-dev contributors

namespace ktsu.JsonRequiredConditionally.Tests;

using System.Collections.ObjectModel;
using System.Text.Json;
using System.Text.Json.Serialization;

/// <summary>
/// A decorated member System.Text.Json never writes during deserialization (a get-only property
/// that is not constructor-bound) cannot be validated: the payload's value for it is discarded, so
/// checking it would pass or fail on JSON the caller never receives. Such a rule is refused on first
/// use, the way a sibling that can never match already is (#132).
/// </summary>
[TestClass]
public class UnpopulatedMemberTests
{
	private static JsonSerializerOptions CreateOptions() =>
		new() { Converters = { new JsonStringEnumConverter(), new JsonRequiredConditionallyConverterFactory() } };

	[TestMethod]
	[DataRow(/*lang=json,strict*/ """{"Tags":["a"]}""")]
	[DataRow(/*lang=json,strict*/ """{"Tags":[]}""")]
	public void GetOnlyNotEmptyMemberThrowsOnFirstUse(string json)
	{
		InvalidOperationException exception = Assert.ThrowsExactly<InvalidOperationException>(
			() => JsonSerializer.Deserialize<GetOnlyNotEmptyConfig>(json, CreateOptions()));

		Assert.Contains(nameof(JsonRequiredAndNotEmptyAttribute), exception.Message);
		Assert.Contains(nameof(GetOnlyNotEmptyConfig), exception.Message);
		Assert.Contains(nameof(GetOnlyNotEmptyConfig.Tags), exception.Message);
	}

	[TestMethod]
	[DataRow(/*lang=json,strict*/ """{"Kind":"Advanced","Tuning":"x"}""")]
	[DataRow(/*lang=json,strict*/ """{"Kind":"Advanced"}""")]
	public void GetOnlySiblingRequiredMemberThrowsOnFirstUse(string json)
	{
		InvalidOperationException exception = Assert.ThrowsExactly<InvalidOperationException>(
			() => JsonSerializer.Deserialize<GetOnlySiblingConfig>(json, CreateOptions()));

		Assert.Contains(nameof(JsonRequiredIfSiblingIsAttribute), exception.Message);
		Assert.Contains(nameof(GetOnlySiblingConfig), exception.Message);
		Assert.Contains(nameof(GetOnlySiblingConfig.Tuning), exception.Message);
	}

	[TestMethod]
	public void ConstructorBoundGetOnlyMembersStillValidate()
	{
		JsonRequiredConditionallyException exception = Assert.ThrowsExactly<JsonRequiredConditionallyException>(
			() => JsonSerializer.Deserialize<ConstructorBoundGetOnlyConfig>(
				/*lang=json,strict*/ """{"Kind":"Advanced","Tags":[]}""", CreateOptions()));

		Assert.AreSequenceEqual(new List<string> { "Tuning" }, [.. exception.MissingProperties]);
		Assert.AreSequenceEqual(new List<string> { "Tags" }, [.. exception.EmptyProperties]);

		ConstructorBoundGetOnlyConfig? config = JsonSerializer.Deserialize<ConstructorBoundGetOnlyConfig>(
			/*lang=json,strict*/ """{"Kind":"Advanced","Tuning":"x","Tags":["a"]}""", CreateOptions());

		Assert.IsNotNull(config);
		Assert.AreEqual("x", config.Tuning);
		Assert.AreSequenceEqual(new List<string> { "a" }, [.. config.Tags]);
	}

	[TestMethod]
	public void InitOnlyMembersStillValidate()
	{
		JsonRequiredConditionallyException exception = Assert.ThrowsExactly<JsonRequiredConditionallyException>(
			() => JsonSerializer.Deserialize<InitOnlyConfig>(
				/*lang=json,strict*/ """{"Kind":"Advanced","Tags":[]}""", CreateOptions()));

		Assert.AreSequenceEqual(new List<string> { "Tuning" }, [.. exception.MissingProperties]);
		Assert.AreSequenceEqual(new List<string> { "Tags" }, [.. exception.EmptyProperties]);
	}

	[TestMethod]
	public void GetOnlyMemberDoesNotBreakSerialization()
	{
		// Write is not validated, so it never compiles rules and must keep working.
		string json = JsonSerializer.Serialize(new GetOnlyNotEmptyConfig(), CreateOptions());

		Assert.AreEqual(/*lang=json,strict*/ """{"Tags":[]}""", json);
	}
}

/// <summary>A non-empty rule on a get-only collection System.Text.Json never fills.</summary>
public sealed class GetOnlyNotEmptyConfig
{
	/// <summary>Gets the tags.</summary>
	[JsonRequiredAndNotEmpty]
	public Collection<string> Tags { get; } = [];
}

/// <summary>A sibling rule on a get-only property System.Text.Json never sets.</summary>
public sealed class GetOnlySiblingConfig
{
	/// <summary>Gets or sets the kind.</summary>
	public Kind Kind { get; set; }

	/// <summary>Gets the tuning.</summary>
	[JsonRequiredIfSiblingIs(nameof(Kind), Kind.Advanced)]
	public string? Tuning { get; }
}

/// <summary>Get-only decorated members bound through the constructor.</summary>
/// <param name="kind">The kind.</param>
/// <param name="tuning">The tuning.</param>
/// <param name="tags">The tags.</param>
[method: JsonConstructor]
public sealed class ConstructorBoundGetOnlyConfig(Kind kind, string? tuning, IReadOnlyList<string> tags)
{
	/// <summary>Gets the kind.</summary>
	public Kind Kind { get; } = kind;

	/// <summary>Gets the tuning.</summary>
	[JsonRequiredIfSiblingIs(nameof(Kind), Kind.Advanced)]
	public string? Tuning { get; } = tuning;

	/// <summary>Gets the tags.</summary>
	[JsonRequiredAndNotEmpty]
	public IReadOnlyList<string> Tags { get; } = tags;
}

/// <summary>Decorated <c>init</c>-only members.</summary>
public sealed class InitOnlyConfig
{
	/// <summary>Gets the kind.</summary>
	public Kind Kind { get; init; }

	/// <summary>Gets the tuning.</summary>
	[JsonRequiredIfSiblingIs(nameof(Kind), Kind.Advanced)]
	public string? Tuning { get; init; }

	/// <summary>Gets the tags.</summary>
	[JsonRequiredAndNotEmpty]
	public IReadOnlyList<string> Tags { get; init; } = [];
}
