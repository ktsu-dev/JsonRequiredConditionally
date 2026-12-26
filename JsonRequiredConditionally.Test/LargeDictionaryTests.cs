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
	// Growth is measured rather than wall time, so a slow or coverage-instrumented runner, which slows
	// both sizes alike, cannot fail the test. Quadrupling the entries quadruples linear pairing but
	// multiplies quadratic pairing by 16; the bound sits between the two.
	private const int SmallCount = 20_000;
	private const int LargeCount = SmallCount * 4;
	private const double MaxGrowth = 10;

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

	// The best of three runs, which discards a run that a garbage collection or JIT pause landed in.
	private static double BestMilliseconds(Action action)
	{
		double best = double.MaxValue;

		for (int run = 0; run < 3; run++)
		{
			Stopwatch stopwatch = Stopwatch.StartNew();
			action();
			best = Math.Min(best, stopwatch.Elapsed.TotalMilliseconds);
		}

		return best;
	}

	private static void AssertLinear(Func<int, Action> deserialize, string what)
	{
		Action small = deserialize(SmallCount);
		Action large = deserialize(LargeCount);

		// Warm up the converter and contract caches, so the timing measures only the walk.
		small();

		double smallMs = BestMilliseconds(small);
		double largeMs = BestMilliseconds(large);
		double growth = largeMs / Math.Max(smallMs, 1);

		Assert.IsLessThan(MaxGrowth, growth, $"{what}: {SmallCount} entries took {smallMs:F0} ms and {LargeCount} took {largeMs:F0} ms, {growth:F1}x for 4x the entries.");
	}

	[TestMethod]
	public void LargeStringDictionaryBesideARuleIsValidatedInLinearTime()
	{
		JsonSerializerOptions options = CreateOptions();

		TaggedConfig? config = JsonSerializer.Deserialize<TaggedConfig>(
			$$"""{"Kind":"Basic","Tags":{{BuildObject(LargeCount, i => "\"v\"")}}}""", options);

		Assert.IsNotNull(config);
		Assert.HasCount(LargeCount, config.Tags!);

		AssertLinear(
			count =>
			{
				string json = $$"""{"Kind":"Basic","Tags":{{BuildObject(count, i => "\"v\"")}}}""";
				return () => JsonSerializer.Deserialize<TaggedConfig>(json, options);
			},
			"String tags");
	}

	[TestMethod]
	public void LargeDecoratedDictionaryIsValidatedInLinearTime()
	{
		JsonSerializerOptions options = CreateOptions();

		JsonRequiredConditionallyException exception = Assert.ThrowsExactly<JsonRequiredConditionallyException>(
			() => JsonSerializer.Deserialize<CollectionConfig>(
				$$"""{"Items":[],"Lookup":{{BuildObject(LargeCount, i => i == LargeCount - 1 ? """{"Kind":"Advanced"}""" : """{"Kind":"Basic"}""")}}}""", options));

		Assert.AreSequenceEqual(
			new List<string> { $"Lookup.{LargeCount - 1}.Tuning" },
			[.. exception.MissingProperties],
			Microsoft.VisualStudio.TestTools.UnitTesting.SequenceOrder.InAnyOrder);

		AssertLinear(
			count =>
			{
				string json = $$"""{"Items":[],"Lookup":{{BuildObject(count, i => """{"Kind":"Basic"}""")}}}""";
				return () => JsonSerializer.Deserialize<CollectionConfig>(json, options);
			},
			"Decorated entries");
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
