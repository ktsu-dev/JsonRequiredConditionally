// Copyright (c) 2023-2026 ktsu-dev contributors

namespace ktsu.JsonRequiredConditionally.Tests;

using System.Text.Json;
using System.Text.Json.Serialization;

/// <summary>A claimed holder with a <see cref="Memory{T}"/> of a decorated type.</summary>
public sealed class ClaimedMemoryHolder
{
	[JsonRequiredAndNotEmpty]
	public string? X { get; set; }

	public Memory<SimpleConfig> Items { get; set; }
}

/// <summary>A claimed holder with a <see cref="ReadOnlyMemory{T}"/> of a decorated type.</summary>
public sealed class ClaimedReadOnlyMemoryHolder
{
	[JsonRequiredAndNotEmpty]
	public string? X { get; set; }

	public ReadOnlyMemory<SimpleConfig> Items { get; set; }
}

/// <summary>A claimed holder with a nullable <see cref="Memory{T}"/> of a decorated type.</summary>
public sealed class ClaimedNullableMemoryHolder
{
	[JsonRequiredAndNotEmpty]
	public string? X { get; set; }

	public Memory<SimpleConfig>? Items { get; set; }
}

/// <summary>A claimed holder with a <see cref="Memory{T}"/> of arrays of a decorated type.</summary>
public sealed class ClaimedMemoryOfArraysHolder
{
	[JsonRequiredAndNotEmpty]
	public string? X { get; set; }

	public Memory<SimpleConfig[]> Items { get; set; }
}

/// <summary>Reaches a decorated type only through a <see cref="Memory{T}"/>, with no decorated member of its own.</summary>
public sealed class MemoryOnlyHolder
{
	public Memory<SimpleConfig> Items { get; set; }
}

/// <summary>
/// System.Text.Json reads <see cref="Memory{T}"/> and <see cref="ReadOnlyMemory{T}"/> from a JSON array,
/// but neither implements <see cref="System.Collections.IList"/> or <see cref="System.Collections.IEnumerable"/>,
/// so a claimed holder used to materialize them factory-free and never walk the elements (#101).
/// </summary>
[TestClass]
public class MemoryMemberTests
{
	private static JsonSerializerOptions CreateOptions() =>
		new() { Converters = { new JsonStringEnumConverter(), new JsonRequiredConditionallyConverterFactory() } };

	[TestMethod]
	public void ClaimedHolderValidatesMemoryElements()
	{
		JsonRequiredConditionallyException exception = Assert.ThrowsExactly<JsonRequiredConditionallyException>(
			() => JsonSerializer.Deserialize<ClaimedMemoryHolder>(
				"""{"X":"x","Items":[{"Kind":"Advanced","Tuning":"t"},{"Kind":"Advanced"}]}""", CreateOptions()));

		Assert.AreSequenceEqual(new List<string> { "Items[1].Tuning" }, [.. exception.MissingProperties]);
	}

	[TestMethod]
	public void ClaimedHolderValidatesReadOnlyMemoryElements()
	{
		JsonRequiredConditionallyException exception = Assert.ThrowsExactly<JsonRequiredConditionallyException>(
			() => JsonSerializer.Deserialize<ClaimedReadOnlyMemoryHolder>(
				"""{"X":"x","Items":[{"Kind":"Advanced"}]}""", CreateOptions()));

		Assert.AreSequenceEqual(new List<string> { "Items[0].Tuning" }, [.. exception.MissingProperties]);
	}

	[TestMethod]
	public void ClaimedHolderValidatesNullableMemoryElements()
	{
		JsonRequiredConditionallyException exception = Assert.ThrowsExactly<JsonRequiredConditionallyException>(
			() => JsonSerializer.Deserialize<ClaimedNullableMemoryHolder>(
				"""{"X":"x","Items":[{"Kind":"Advanced"}]}""", CreateOptions()));

		Assert.AreSequenceEqual(new List<string> { "Items[0].Tuning" }, [.. exception.MissingProperties]);
	}

	[TestMethod]
	public void ClaimedHolderValidatesArraysInsideMemory()
	{
		JsonRequiredConditionallyException exception = Assert.ThrowsExactly<JsonRequiredConditionallyException>(
			() => JsonSerializer.Deserialize<ClaimedMemoryOfArraysHolder>(
				"""{"X":"x","Items":[[{"Kind":"Basic"}],[{"Kind":"Advanced"}]]}""", CreateOptions()));

		Assert.AreSequenceEqual(new List<string> { "Items[1][0].Tuning" }, [.. exception.MissingProperties]);
	}

	[TestMethod]
	public void HolderReachingRulesOnlyThroughMemoryReportsTheFullPath()
	{
		JsonRequiredConditionallyException exception = Assert.ThrowsExactly<JsonRequiredConditionallyException>(
			() => JsonSerializer.Deserialize<MemoryOnlyHolder>(
				"""{"Items":[{"Kind":"Advanced"},{"Kind":"Advanced"}]}""", CreateOptions()));

		Assert.AreSequenceEqual(new List<string> { "Items[0].Tuning", "Items[1].Tuning" }, [.. exception.MissingProperties]);
	}

	[TestMethod]
	public void ValidMemoryPayloadsAreAccepted()
	{
		JsonSerializerOptions options = CreateOptions();

		ClaimedMemoryHolder? memory = JsonSerializer.Deserialize<ClaimedMemoryHolder>(
			"""{"X":"x","Items":[{"Kind":"Advanced","Tuning":"t"},{"Kind":"Basic"}]}""", options);
		ClaimedReadOnlyMemoryHolder? readOnlyMemory = JsonSerializer.Deserialize<ClaimedReadOnlyMemoryHolder>(
			"""{"X":"x","Items":[{"Kind":"Advanced","Tuning":"t"}]}""", options);
		ClaimedNullableMemoryHolder? nullableMemory = JsonSerializer.Deserialize<ClaimedNullableMemoryHolder>(
			"""{"X":"x","Items":null}""", options);

		Assert.AreEqual(2, memory!.Items.Length);
		Assert.AreEqual("t", memory.Items.Span[0].Tuning);
		Assert.AreEqual(1, readOnlyMemory!.Items.Length);
		Assert.IsNull(nullableMemory!.Items);
	}
}
