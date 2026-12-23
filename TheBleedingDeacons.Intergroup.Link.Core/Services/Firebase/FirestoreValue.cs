using System.Globalization;
using System.Text.Json;

namespace TheBleedingDeacons.Intergroup.Link.Services;

/// <summary>Firestore's REST shape for values.</summary>
internal static class FirestoreValue
{
	public static string Text(JsonElement document, string field) =>
		TryField(document, field, out var value) ? FirebaseHttp.Text(value, "stringValue") : string.Empty;

	public static long Integer(JsonElement document, string field) =>
		TryField(document, field, out var value) ? FirebaseHttp.Number(value, "integerValue") : 0;

	public static Dictionary<string, object> Integer(long value) => new(StringComparer.Ordinal)
	{
		["integerValue"] = value.ToString(CultureInfo.InvariantCulture),
	};

	public static Dictionary<string, object> Flag(bool value) => new(StringComparer.Ordinal)
	{
		["booleanValue"] = value,
	};

	/// <summary>A message's id, from the end of its document name.</summary>
	public static long IdOf(JsonElement document)
	{
		var name = FirebaseHttp.Text(document, "name");
		var tail = name[(name.LastIndexOf('/') + 1)..];

		return long.TryParse(tail, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id) ? id : 0;
	}

	public static Dictionary<string, object> Filter(string field, string op, Dictionary<string, object> value) =>
		new(StringComparer.Ordinal)
		{
			["fieldFilter"] = new Dictionary<string, object>(StringComparer.Ordinal)
			{
				["field"] = new Dictionary<string, string>(StringComparer.Ordinal) { ["fieldPath"] = field },
				["op"] = op,
				["value"] = value,
			},
		};

	public static Dictionary<string, object> Ascending(string field) => new(StringComparer.Ordinal)
	{
		["field"] = new Dictionary<string, string>(StringComparer.Ordinal) { ["fieldPath"] = field },
		["direction"] = "ASCENDING",
	};

	public static Dictionary<string, object> Descending(string field) => new(StringComparer.Ordinal)
	{
		["field"] = new Dictionary<string, string>(StringComparer.Ordinal) { ["fieldPath"] = field },
		["direction"] = "DESCENDING",
	};

	/// <summary>The last part of a document's name: its id.</summary>
	public static string NameOf(JsonElement document)
	{
		var name = FirebaseHttp.Text(document, "name");

		return name[(name.LastIndexOf('/') + 1)..];
	}

	/// <summary>A timestamp field, or the start of time when it is missing or unreadable.</summary>
	public static DateTimeOffset Timestamp(JsonElement document, string field)
	{
		var text = TryField(document, field, out var value) ? FirebaseHttp.Text(value, "timestampValue") : string.Empty;

		return DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var at)
			? at
			: DateTimeOffset.MinValue;
	}

	/// <summary>A boolean field, or null when there is none.</summary>
	public static bool? Boolean(JsonElement document, string field) =>
		TryField(document, field, out var value)
		&& value.ValueKind == JsonValueKind.Object
		&& value.TryGetProperty("booleanValue", out var flag)
		&& flag.ValueKind is JsonValueKind.True or JsonValueKind.False
			? flag.GetBoolean()
			: null;

	private static bool TryField(JsonElement document, string field, out JsonElement value)
	{
		value = default;

		return document.TryGetProperty("fields", out var fields) && fields.TryGetProperty(field, out value);
	}
}
