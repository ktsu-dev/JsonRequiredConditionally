# ktsu.JsonRequiredConditionally

> A System.Text.Json attribute that makes a property required only when a sibling property has a given value, enforced during deserialization.

[![License](https://img.shields.io/github/license/ktsu-dev/JsonRequiredConditionally.svg?label=License&logo=nuget)](LICENSE.md)
[![NuGet Version](https://img.shields.io/nuget/v/ktsu.JsonRequiredConditionally?label=Stable&logo=nuget)](https://nuget.org/packages/ktsu.JsonRequiredConditionally)
[![NuGet Version](https://img.shields.io/nuget/vpre/ktsu.JsonRequiredConditionally?label=Latest&logo=nuget)](https://nuget.org/packages/ktsu.JsonRequiredConditionally)
[![NuGet Downloads](https://img.shields.io/nuget/dt/ktsu.JsonRequiredConditionally?label=Downloads&logo=nuget)](https://nuget.org/packages/ktsu.JsonRequiredConditionally)
[![GitHub commit activity](https://img.shields.io/github/commit-activity/m/ktsu-dev/JsonRequiredConditionally?label=Commits&logo=github)](https://github.com/ktsu-dev/JsonRequiredConditionally/commits/main)
[![GitHub contributors](https://img.shields.io/github/contributors/ktsu-dev/JsonRequiredConditionally?label=Contributors&logo=github)](https://github.com/ktsu-dev/JsonRequiredConditionally/graphs/contributors)
[![GitHub Actions Workflow Status](https://img.shields.io/github/actions/workflow/status/ktsu-dev/JsonRequiredConditionally/dotnet.yml?branch=main&label=Build&logo=github)](https://github.com/ktsu-dev/JsonRequiredConditionally/actions)

## Introduction

`ktsu.JsonRequiredConditionally` fills a gap in System.Text.Json's built-in `[JsonRequired]`: a property that
is only mandatory under some condition, typically the value of a sibling discriminator property. Rather than
hand-rolling that check in a custom converter or in post-deserialization validation, decorate the member with
`[JsonRequiredIfSiblingIs(nameof(Sibling), value)]` and register one factory. The library walks the whole
materialized object graph — nested objects, arrays, and dictionaries — and reports every violation it finds in
a single exception, with a path to each one.

## Features

- **Conditional requirement**: `[JsonRequiredIfSiblingIs(nameof(Sibling), value)]` marks a member required
  only when a sibling holds a specific value.
- **OR within a sibling, AND across siblings**: repeat the attribute with the same sibling name to accept
  several qualifying values; use different sibling names to require all of several conditions at once.
- **Presence-based, like `[JsonRequired]`**: for `[JsonRequiredIfSiblingIs]`, a required property that
  is physically present in the payload passes even when its value is `null`.
  `[JsonRequiredAndNotEmpty]` is the one stated exception: it treats `null`, and other empty values, as
  a violation. See [Semantics](#semantics) and [`[JsonRequiredAndNotEmpty]`](#jsonrequiredandnotempty).
- **Whole-graph validation**: nested objects, arrays, and dictionaries are all walked, and every missing
  property is reported together, not just the first.
- **Path-qualified errors**: `JsonRequiredConditionallyException.MissingProperties` reports paths such as
  `Child.Tuning`, `Children[1].Tuning`, and `Lookup.a.Tuning`, not bare member names.
- **Drop-in converter factory**: one line in `JsonSerializerOptions.Converters` opts a whole object graph in;
  types with no decorated members keep the serializer's normal fast path.

## Installation

### Package Manager Console

```powershell
Install-Package ktsu.JsonRequiredConditionally
```

### .NET CLI

```bash
dotnet add package ktsu.JsonRequiredConditionally
```

### Package Reference

```xml
<PackageReference Include="ktsu.JsonRequiredConditionally" Version="x.y.z" />
```

## Usage Examples

### Basic Example

Decorate the conditionally-required member, then register the factory once:

```csharp
using ktsu.JsonRequiredConditionally;
using System.Text.Json;
using System.Text.Json.Serialization;

public sealed class Config
{
	public Kind Kind { get; set; }

	[JsonRequiredIfSiblingIs(nameof(Kind), Kind.Advanced)]
	public string? Tuning { get; set; }
}

JsonSerializerOptions options = new()
{
	Converters =
	{
		// Needed only because this example writes Kind as a string ("Advanced"); it is not a
		// requirement of JsonRequiredConditionally itself, which works with any converter setup.
		new JsonStringEnumConverter(),
		new JsonRequiredConditionallyConverterFactory(),
	},
};

// throws JsonRequiredConditionallyException
JsonSerializer.Deserialize<Config>("""{"Kind":"Advanced"}""", options);

// succeeds
JsonSerializer.Deserialize<Config>("""{"Kind":"Basic"}""", options);
```

### Combining Conditions

Attributes group implicitly by sibling name. Values within a group are OR-ed; the groups themselves
are AND-ed.

```csharp
[JsonRequiredIfSiblingIs(nameof(Kind), Kind.Advanced)]
[JsonRequiredIfSiblingIs(nameof(Kind), Kind.Expert)]
[JsonRequiredIfSiblingIs(nameof(Mode), Mode.Remote)]
public string? Tuning { get; set; }
// required when (Kind is Advanced OR Expert) AND (Mode is Remote)
```

This is what makes the common case — one enum sibling with several qualifying values — expressible.
AND-ing those would be unsatisfiable, since `Kind` cannot be both `Advanced` and `Expert`.

## Semantics

**Presence satisfies the requirement, not non-nullness, for `[JsonRequiredIfSiblingIs]`.** A required
property that is physically present passes even when its value is `null`. This mirrors how
`[JsonRequired]` itself behaves.

```jsonc
{ "Kind": "Advanced" }                  // absent  -> throws
{ "Kind": "Advanced", "Tuning": null }  // present -> passes
```

`[JsonRequiredAndNotEmpty]` is the one stated exception to this rule: it treats `null`, along with
other empty values, as a violation rather than as satisfying presence. See
[`[JsonRequiredAndNotEmpty]`](#jsonrequiredandnotempty) below.

**Absent siblings read as their CLR default.** Sibling values are read from the materialized object,
so a sibling missing from the payload reads as `default`. An enum sibling whose zero value is a
meaningful case is therefore matched by an absent sibling:

```csharp
[JsonRequiredIfSiblingIs(nameof(Kind), Kind.Basic)]  // Basic == 0
public string? Name { get; set; }
// {} -> Kind defaults to Basic, so Name is required
```

If you need to distinguish "absent" from "defaulted", mark the sibling `[JsonRequired]` or make it
nullable.

**An unresolvable sibling name throws `InvalidOperationException`** the first time the type is used.
A typo'd `nameof` target is a coding error, and failing loudly beats a rule that quietly never fires.

**The attribute value is widened to the sibling's type before comparing.** An attribute argument can
only be a compile-time constant, so it is routinely a different type from the sibling it is compared
against. `[JsonRequiredIfSiblingIs(nameof(Count), 1)]` matches a `long`, `short`, `byte`, `uint` or
`nint` sibling, and an enum sibling is matched by an `int`, by another enum with the same underlying
value, or by the enum member's own name written as a string:

```csharp
[JsonRequiredIfSiblingIs(nameof(Kind), "Advanced")]  // matches Kind == Kind.Advanced
```

A `float` and a `double` are compared at `float` precision, whichever of the two is the constant:
`0.1f` against a `double` sibling matches a payload `0.1`, and so does `0.1` against a `float` sibling.

Only numbers widen to other numbers. Strings, bools and chars are never coerced in either direction:
a string sibling is compared ordinally against string constants only, a number is never formatted
into a string or parsed out of one to make it match, and `0`/`1` never match a `bool` sibling nor
`65` a `char` one. **A pairing that could never match throws
`InvalidOperationException`** at first use, for the same reason an unresolvable sibling name does.

**A sibling declared as `object`, `JsonElement` or `JsonNode` is rejected** for any non-null value.
System.Text.Json materializes such a member as an uninterpreted JSON value, which never equals an
attribute constant, so the rule would compile and then never fire. Declare the sibling with a concrete
type (`string`, a number, or an enum) instead. A `null` value is still accepted.

**A `null` value against a non-nullable value-type sibling is rejected** too. An `int`, an enum or a
`Guid` is never null, so `[JsonRequiredIfSiblingIs(nameof(Count), null)]` on an `int Count` would never
fire. Declare the sibling as `int?` to require the member when the sibling is absent or null.

**Members System.Text.Json would not populate are not validated below.** A get-only property on a
`struct` is one of these: System.Text.Json uses a value type's implicit parameterless constructor
unless an explicit `[JsonConstructor]` says otherwise, so such a property keeps its default and the
JSON that would have fed it is discarded. Nothing beneath it is validated, because validating it would
report violations against a payload the serializer never applied.

**A decorated member System.Text.Json would not populate throws `InvalidOperationException`** at
first use. The usual case is a get-only collection, `public List<string> Tags { get; } = [];`, which
System.Text.Json leaves untouched, so `{"Tags":["a"]}` would satisfy `[JsonRequiredAndNotEmpty]` and
then arrive empty. Give the member a setter or `init` accessor, or bind it through the deserialization
constructor. Serialization is not validated, so writing such a type still works.

**All violations are reported together, with paths.** `JsonRequiredConditionallyException.MissingProperties`
lists every property that was required but absent across the whole object graph, not just the first,
and each entry is a path rather than a bare name:

```csharp
// { "Kind": "Advanced", "Child": { "Kind": "Advanced" } }
exception.MissingProperties   // ["Tuning", "Child.Tuning"]
                              // arrays: "Children[1].Tuning"
                              // dicts:  "Lookup.a.Tuning"
```

A walk can produce two categories of violation, not one. `MissingProperties` covers absence, and
`EmptyProperties` covers a property that was present but carried an empty value under
`[JsonRequiredAndNotEmpty]`. Both are collected across the whole graph in the same pass and a single
`JsonRequiredConditionallyException` reports whichever categories are non-empty. See
[`[JsonRequiredAndNotEmpty]`](#jsonrequiredandnotempty) below.

**Serialization is not validated.** `Write` is plain delegation. It can still throw, but only to refuse
a configuration this library cannot support: `ReferenceHandler.Preserve` (or a custom `ReferenceHandler`) and a type-level
`[JsonObjectCreationHandling]` are rejected on write as well as on read. See
[Limitations](#limitations).

## `[JsonRequiredAndNotEmpty]`

`[JsonRequiredIfSiblingIs]` answers a presence question. `[JsonRequiredAndNotEmpty]` answers a
different one: the property was present, but was there anything in it. It widens this library's scope
from conditional presence to declarative requirement and emptiness validation over the same
System.Text.Json contract model, and it is unconditional: no sibling, no value to match, just present
and non-empty.

```csharp
using ktsu.JsonRequiredConditionally;
using System.Text.Json;

public sealed class Config
{
	[JsonRequiredAndNotEmpty]
	public List<string> Tags { get; set; } = [];
}

JsonSerializerOptions options = new()
{
	Converters = { new JsonRequiredConditionallyConverterFactory() },
};

// throws JsonRequiredConditionallyException: Tags is absent, reported in MissingProperties
JsonSerializer.Deserialize<Config>("""{}""", options);

// throws JsonRequiredConditionallyException: Tags is present but empty, reported in EmptyProperties
JsonSerializer.Deserialize<Config>("""{"Tags":[]}""", options);

// succeeds
JsonSerializer.Deserialize<Config>("""{"Tags":["a"]}""", options);
```

### Semantics

A decorated member is satisfied when its JSON property is present and its value is non-empty:

| Payload | Result |
|---|---|
| property absent | violation, reported as **missing** |
| `null` | violation, reported as **empty** |
| `""` | violation, reported as **empty** |
| `[]` | violation, reported as **empty** |
| `{}` | violation, reported as **empty** |
| `"   "` | satisfied |
| `"x"`, `[1]`, `{"a":1}` | satisfied |
| number, `true`, `false` | satisfied, and always will be |

**Whitespace is not empty.** This follows the framework's own definition, under which a string is empty
when its length is zero. That diverges deliberately from
`System.ComponentModel.DataAnnotations.RequiredAttribute`, which treats a whitespace-only string as
absent. `"   "` satisfies `[JsonRequiredAndNotEmpty]` and would not satisfy `[Required]`.

`EmptyProperties` is where present-but-empty violations land. `MissingProperties` is where absent ones
land, including for members decorated with `[JsonRequiredAndNotEmpty]`.

### Pairing with `[JsonRequired]`

`[JsonRequiredAndNotEmpty]` is self-sufficient. An absent property already lands in
`MissingProperties`, so adding `[JsonRequired]` alongside it is redundant.

Pairing also costs diagnostics. The converter buffers the subtree and deserializes it through a
factory-free clone of your options before this library's own walk runs. System.Text.Json's own
required-property check happens during that inner deserialization, strictly before the walk, so on an
absent property the caller gets System.Text.Json's own `JsonException` instead of reaching the walk
that would have collected every other violation in the payload. One property is named, not the full
list.

There are two narrow reasons someone might still pair them, and neither is a default:

- **`[JsonRequiredAndNotEmpty]` does nothing if the factory is not registered** in
  `JsonSerializerOptions.Converters`, whereas `[JsonRequired]` is enforced by the serializer regardless.
- **`[JsonRequired]` sets `JsonPropertyInfo.IsRequired`**, which schema and OpenAPI generators read.
  `[JsonRequiredAndNotEmpty]` is invisible to them.

### `[MinLength(1)]` as an alternative

`System.ComponentModel.DataAnnotations.MinLengthAttribute` looks like the obvious alternative. It
applies to collections and strings and expresses emptiness directly. Three blockers were measured, not
assumed:

1. **Non-public members are invisible to it.** `Validator.TryValidateObject` reads properties through
   `TypeDescriptor`, which yields public properties only. Internal or private members carrying
   `[JsonInclude]`, a common pattern for non-public DTOs, produced no validation results at all.
2. **It does not recurse.** A holder containing an invalid child was reported valid. Reaching the
   child means hand-writing the walk and the path reporting `GraphValidator` already does.
3. **`[Required]` is non-null, not non-empty, for anything that is not a `System.String`.** A record
   type wrapping `""` passed, because `RequiredAttribute` only special-cases `System.String` itself,
   and semantic string types are routinely records.

None of this makes DataAnnotations a bad choice in general. It simply cannot see what this library
sees: non-public members behind `[JsonInclude]`, nested graphs, and values whose emptiness is only
answerable from the JSON payload itself.

## Supported Frameworks

`net10.0`, `net9.0`, `net8.0`, `net7.0`, `netstandard2.0`, `netstandard2.1`.

`net5.0` and `net6.0` are not supported. The graph walk needs `JsonSerializerOptions.GetTypeInfo`,
introduced in System.Text.Json 7.0; those frameworks resolve System.Text.Json from their shared
framework, where it predates the API. Both are also long out of support.

## How It Works

`[JsonRequired]` maps to `JsonPropertyInfo.IsRequired`, a `bool` baked into a type's contract when
metadata is built — before any JSON is read. A condition that depends on sibling values cannot be
evaluated at that point, because the object does not exist yet. So this library cannot extend the
native required-check and instead supplies a converter.

The converter buffers its subtree, materializes it through a cached copy of your options with the
factory removed, then walks the materialized object graph alongside the JSON, applying rules at every
level. It validates the whole subtree itself rather than relying on System.Text.Json to re-enter it
for nested values — which it cannot, because converter resolution is cached per type, so a
self-referential type would go unvalidated below the outermost level.

The walk takes its member model from `JsonTypeInfo.Properties` — System.Text.Json's own view of which
members it populates — rather than from reflection. That is what keeps `[JsonIgnore]`,
`[JsonInclude]` on non-public members, get-only properties and constructor binding all behaving the
same way in validation as they do in deserialization.

Whether a type is *claimed* is decided before any caller options exist, because a converter factory's
`CanConvert` is given only a `Type`. That check therefore looks for decorated members with fields
included, so a plain public field carrying the attribute claims its type — but the rules themselves are
compiled against your real options, so with `IncludeFields = false` no rule is produced for a field and
nothing is enforced on it, exactly as System.Text.Json would not populate it. With
`IncludeFields = true` the rule exists and is enforced.

A type is claimed if it *reaches* a decorated member, directly or through its member graph. Reaching
rather than merely carrying is what lets violations be reported with paths rooted at the outermost
container.

That includes a list, array or dictionary at the root of the payload. `Deserialize<List<Config>>`
reports every failing element in one exception, as `[0].Tuning` and `[2].Tuning`, and
`Deserialize<Dictionary<string, Config>>` reports `a.Tuning` and `b.Tuning`. Sets, stacks, queues and
other sequences whose order is not their payload order are not claimed at the root, so their elements
are still validated, but one at a time: the first failing element throws, with no index. As a member of
a claimed type, such a collection is walked like a list: each element is read again on its own, so a
failure is reported at its position in the JSON array, as `Items[1].Tuning`.

## Limitations

**Types behind a custom converter are not validated.** System.Text.Json exposes no property model for
a type that has its own `JsonConverter`, so the walk cannot descend through one. Decorated types
reachable only behind a custom converter are skipped. The same holds for a member carrying a
property-level `[JsonConverter]`: that converter decides the member's JSON shape, so the walk does not
descend into the member's value, even when the member's type has rules of its own. Rules on the
decorated member itself, such as `[JsonRequiredAndNotEmpty]`, are still enforced.

**Polymorphic hierarchies are not claimed, and therefore not validated.** A type carrying
`[JsonPolymorphic]` or `[JsonDerivedType]`, or deriving from one that does, is skipped: System.Text.Json
writes and reads the type discriminator around the derived type's converter and refuses outright when
that converter is a custom one, so claiming such a type would break a working polymorphic model on
both read and write merely by registering this library. Refusing to claim keeps it working; the cost is
no enforcement inside the hierarchy. A list or dictionary subclass carrying `[JsonDerivedType]` is skipped
the same way, even at the root, so a decorated element type inside it is claimed on its own: violations
are still enforced, but only the first is reported, and without its index or key.

That cost extends one step further than it first appears. A container whose *only* route to a decorated
type runs through a polymorphic member is itself left unclaimed, so violations found beneath it are
reported with the path rooted at the inner type rather than at the container — `Tuning` rather than
`Shape.Child.Tuning`. The requirement is still enforced; only the prefix is lost. Refusal is also
decided by *declared* type participation, so a decorated class that merely implements an interface
carrying `[JsonDerivedType]` is skipped even when it is deserialized concretely and no polymorphic
dispatch ever happens.

**`JsonObjectCreationHandling.Populate` is not supported and throws `NotSupportedException`.** The
converter re-materializes each claimed subtree into a fresh instance, so the object System.Text.Json
intended to populate would be discarded together with anything already in it. All three routes to
`Populate` are refused — `JsonSerializerOptions.PreferredObjectCreationHandling`, a type-level
`[JsonObjectCreationHandling]`, and a property-level one. Either unregister the factory or stop using
`Populate`.

The options-level and property-level routes throw on **deserialization only**; serializing with them
configured still works, because `Populate` cannot affect writing. The type-level route is the
exception: it throws on both. Claiming a type gives it a converter, which makes its `JsonTypeInfoKind`
`None`, and System.Text.Json then refuses to apply a type-level `[JsonObjectCreationHandling]` to a
contract with no property model — in either direction. There is no working write path to preserve
there, so the library throws first and says why, instead of leaving you with
`InvalidOperationException: Invalid JsonTypeInfo operation for JsonTypeInfoKind 'None'`.

**A type-level `[JsonNumberHandling]` or `[JsonUnmappedMemberHandling]` on a claimed type throws
`NotSupportedException`, on both read and write.** It is the same failure as the type-level
`[JsonObjectCreationHandling]` route: System.Text.Json applies these attributes only to a type it
serializes as an object, and a claimed type has a converter instead. Set
`JsonSerializerOptions.NumberHandling` or `JsonSerializerOptions.UnmappedMemberHandling`, which work
with the factory registered. The attributes also keep working on a type reached through a claimed
holder, since the holder materializes its subtree without this library's converter; only a type the
factory claims itself, such as the root of `Deserialize`/`Serialize`, is refused.

**`ReferenceHandler.Preserve` is not supported and throws `NotSupportedException`, on both read and
write; so does a custom `ReferenceHandler`. `ReferenceHandler.IgnoreCycles` is supported**: it writes
`null` where a cycle would close and does nothing on read, so it carries no reference metadata. The
buffered JSON of a `$ref` node carries none of the referenced object's properties, so every armed
requirement on it would be reported missing, and a `$values` array arrives as a JSON object the walk
cannot descend into. Writing on its own is in fact correct — `Write` delegates through options that
keep the handler — but a document this library emitted with `$id`/`$ref`/`$values` is one it would then
reject on read, so writing is refused too rather than letting the library produce input it cannot
consume. Modelling `$id`/`$ref`/`$values` correctly is future work; until then the error is loud rather
than wrong.

**A set-only property whose type reaches a decorated member throws `NotSupportedException` on
deserialization.** System.Text.Json populates a property with a setter and no getter, such as
`public Cfg? Child { set => child = value; }`, but its value can't be read back, so the requirements
behind it could never be checked. The library refuses it, rather than accepting an invalid payload,
whenever the property sits on a claimed type or on any type nested beneath one. A set-only property on a
type that is not claimed itself still validates, because its own type is claimed directly. Give the
property a getter to have it validated. Serializing is unaffected, since a set-only property is never
written.

**Not compatible with trimming or ahead-of-time compilation.** The factory is annotated with
`[RequiresUnreferencedCode]` and `[RequiresDynamicCode]`; constructing it in a trimmed or AOT-published
application produces a build warning.

**Register the factory in `Converters`, not via `[JsonConverter]`.** A type carrying
`[JsonConverter(typeof(JsonRequiredConditionallyConverterFactory))]` throws `NotSupportedException` on
both read and write, whether or not the factory is also in `Converters`. The converter materializes
each claimed subtree through a copy of the options with the factory removed from `Converters`, but a
type-level attribute comes from the type's own metadata, so that copy would resolve the same converter
again and recurse until the process overflowed its stack. A property-level `[JsonConverter]` naming the
factory does not recurse and does validate, but its violations lose the holder's path prefix (`Tuning`
rather than `Inner.Tuning`), so `Converters` is the supported route there too.

## API Reference

### `JsonRequiredIfSiblingIsAttribute`

Marks a property or field as required during deserialization only when a named sibling member has one
of the given values. Repeatable; `AllowMultiple = true`, `Inherited = true`.

#### Constructor

| Signature | Description |
|-----------|-------------|
| `JsonRequiredIfSiblingIsAttribute(string siblingName, object? value)` | `siblingName` is the CLR name of the sibling to inspect (use `nameof`); `value` is one value that satisfies the condition. |

#### Properties

| Name | Type | Description |
|------|------|-------------|
| `SiblingName` | `string` | The CLR name of the sibling member to inspect. |
| `Value` | `object?` | The value the sibling must have for the decorated member to be required. |

### `JsonRequiredAndNotEmptyAttribute`

Marks a property or field as required during deserialization and additionally requires its value to be
non-empty. Parameterless, and carries no state. `AllowMultiple = false`, `Inherited = true`.

### `JsonRequiredConditionallyConverterFactory`

A `JsonConverterFactory` that claims any type reaching a member decorated with
`JsonRequiredIfSiblingIsAttribute` or `JsonRequiredAndNotEmptyAttribute`. Add one instance to
`JsonSerializerOptions.Converters`. Types with no decorated members are not claimed and keep the
serializer's normal fast path.

### `JsonRequiredConditionallyException`

A `JsonException` thrown when one or more properties failed a requirement declared by this library:
absent when required, or present but empty when required to be non-empty.

#### Properties

| Name | Type | Description |
|------|------|-------------|
| `MissingProperties` | `IReadOnlyList<string>` | The paths of every property that was required but absent, e.g. `Tuning`, `Child.Tuning`, `Children[1].Tuning`, `Lookup.a.Tuning`. A property decorated with `[JsonRequiredAndNotEmpty]` that was absent entirely lands here, not in `EmptyProperties`. |
| `EmptyProperties` | `IReadOnlyList<string>` | The paths of every property that was present but carried an empty value, in the same path format. |

## Contributing

Contributions are welcome! Feel free to open issues or submit pull requests.

## License

This project is licensed under the MIT License. See the [LICENSE.md](LICENSE.md) file for details.
