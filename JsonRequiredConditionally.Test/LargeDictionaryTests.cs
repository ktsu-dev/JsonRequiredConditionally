// Copyright (c) 2023-2026 ktsu-dev contributors

namespace ktsu.JsonRequiredConditionally.Tests;

using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

/// <summary>
/// A string-keyed dictionary is paired with its JSON object through one name map, not one linear
/// <see cref="JsonElement.TryGetProperty(string, out JsonElement)"/> scan per entry, so its cost is
/// linear in its size (#58).
/// </summary>
[TestClass]
public class LargeDictionaryTests
{
	// Quadratic pairing took about 12 s for this many entries; linear pairing takes milliseconds.
	private const int EntryCount = 80_000;

	private static readonly TimeSpan Budget = TimeSpan.FromSeconds(2);

	private static JsonSerializerOptions CreateOptions() =>
		new() { Converters = { new JsonStringEnumConverter(), new JsonRequiredConditionallyConverterFactory() } };

	private static string BuildObject(int count, Func<int, string> value)
	{
		StringBuilder builder = new("{");

		for (int i = 0; i < count; i++)
		{
			if (i > 0)
			{
				builder.Append(',');
			}

			builder.Append('"').Append(i.ToString(CultureInfo.InvariantCulture)).Append("\":").Append(value(i));
		}

		return builder.Append('}').ToString();
	}

	private static TimeSpan Time(Action action)
	{
		Stopwatch stopwatch = Stopwatch.StartNew();
		action();
		return stopwatch.Elapsed;
	}

	[TestMethod]
	public void LargeStringDictionaryBesideARuleIsValidatedInLinearTime()
	{
		JsonSerializerOptions options = CreateOptions();
		string json = $$"""{"Kind":"Basic","Tags":{{BuildObject(EntryCount, i => "\"v\"")}}}""";

		// Warm up the converter and contract caches, so the timing measures only the walk.
		_ = JsonSerializer.Deserialize<TaggedConfig>("""{"Kind":"Basic","Tags":{"a":"b"}}""", options);

		TaggedConfig? config = null;
		TimeSpan elapsed = Time(() => config = JsonSerializer.Deserialize<TaggedConfig>(json, options));

		Assert.IsNotNull(config);
		Assert.HasCount(EntryCount, config.Tags!);
		Assert.IsLessThan(Budget, elapsed, $"Deserializing {EntryCount} string tags took {elapsed}.");
	}

	[TestMethod]
	public void LargeDecoratedDictionaryIsValidatedInLinearTime()
	{
		JsonSerializerOptions options = CreateOptions();
		string json = $$"""{"Items":[],"Lookup":{{BuildObject(EntryCount, i => i == EntryCount - 1 ? """{"Kind":"Advanced"}""" : """{"Kind":"Basic"}""")}}}""";

		_ = JsonSerializer.Deserialize<CollectionConfig>("""{"Items":[],"Lookup":{"a":{"Kind":"Basic"}}}""", options);

		JsonRequiredConditionallyException? exception = null;
		TimeSpan elapsed = Time(() => exception = Assert.ThrowsExactly<JsonRequiredConditionallyException>(
			() => JsonSerializer.Deserialize<CollectionConfig>(json, options)));

		Assert.AreSequenceEqual(
			new List<string> { $"Lookup.{EntryCount - 1}.Tuning" },
			[.. exception!.MissingProperties],
			Microsoft.VisualStudio.TestTools.UnitTesting.SequenceOrder.InAnyOrder);
		Assert.IsLessThan(Budget, elapsed, $"Validating {EntryCount} decorated entries took {elapsed}.");
	}

	[TestMethod]
	public void RepeatedOrdinalKeyIsPairedWithItsLastOccurrence()
	{
		// System.Text.Json keeps the last occurrence of a repeated dictionary key, so the name map
		// has to pair that one, as TryGetProperty did.
		JsonRequiredConditionallyException exception = Assert.ThrowsExactly<JsonRequiredConditionallyException>(
			() => JsonSerializer.Deserialize<CollectionConfig>(
				"""{"Items":[],"Lookup":{"a":{"Kind":"Advanced","Tuning":"x"},"a":{"Kind":"Advanced"}}}""", CreateOptions()));

		Assert.AreSequenceEqual(new List<string> { "Lookup.a.Tuning" }, [.. exception.MissingProperties], Microsoft.VisualStudio.TestTools.UnitTesting.SequenceOrder.InAnyOrder);
	}
}
