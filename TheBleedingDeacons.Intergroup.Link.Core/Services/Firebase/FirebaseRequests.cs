using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Serilog;
using TheBleedingDeacons.Intergroup.Link.Models;

namespace TheBleedingDeacons.Intergroup.Link.Services;

/// <summary>
/// How every part of the Firebase client asks: a Function, a Firestore query, or a field
/// of this phone's own record. One object, so that they share one sign-in.
/// </summary>
internal sealed class FirebaseRequests(HttpClient http, FirebaseConfiguration firebase)
{
	private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

	private readonly HttpClient _http = http;
	private readonly FirebaseConfiguration _firebase = firebase;
	private readonly FirebaseIdentity _identity = new(http, firebase);

	public FirebaseConfiguration Configuration => _firebase;

	/// <summary>This phone's sign-in, which only this object holds.</summary>
	public FirebaseIdentity Identity => _identity;

	/// <summary>Run a query, and answer the documents' fields, or why it couldn't.</summary>
	public async Task<(List<JsonElement>? Rows, FellowshipFailure Failure)> QueryAsync(
		string url,
		FirebaseUser user,
		Dictionary<string, object> query,
		CancellationToken cancellationToken)
	{
		var (json, status) = await SendAsync(
			HttpMethod.Post,
			new Uri(url),
			user.IdToken,
			new Dictionary<string, object>(StringComparer.Ordinal) { ["structuredQuery"] = query },
			cancellationToken).ConfigureAwait(false);

		if (status is null)
		{
			return (null, FellowshipFailure.Network);
		}

		if (!IsSuccess(status.Value))
		{
			return (null, FailureFor(status.Value));
		}

		var rows = new List<JsonElement>();

		if (json is { ValueKind: JsonValueKind.Array } array)
		{
			foreach (var row in array.EnumerateArray())
			{
				// An empty answer is one row with only a readTime.
				if (row.TryGetProperty("document", out var document))
				{
					rows.Add(document);
				}
			}
		}

		return (rows, FellowshipFailure.None);
	}

	public async Task<Called> CallAsync(string name, string idToken, object data, CancellationToken cancellationToken)
	{
		var (json, status) = await SendAsync(
			HttpMethod.Post,
			_firebase.Function(name),
			idToken,
			new Dictionary<string, object>(StringComparer.Ordinal) { ["data"] = data },
			cancellationToken).ConfigureAwait(false);

		if (status is null)
		{
			return new Called { Arrived = false };
		}

		if (IsSuccess(status.Value) && json is { ValueKind: JsonValueKind.Object } answer && answer.TryGetProperty("result", out var result))
		{
			return new Called { Arrived = true, Succeeded = true, Result = result };
		}

		if (json is { ValueKind: JsonValueKind.Object } refused && refused.TryGetProperty("error", out var error))
		{
			var reason = error.TryGetProperty("details", out var details) ? FirebaseHttp.Text(details, "reason") : string.Empty;

			return new Called { Arrived = true, Reason = reason, Message = FirebaseHttp.Text(error, "message") };
		}

		return new Called { Arrived = true };
	}

	/// <summary>Set one field of this phone's own record.</summary>
	public async Task<bool> UpdateDeviceAsync(
		string token,
		string field,
		Dictionary<string, object> fields,
		CancellationToken cancellationToken)
	{
		var (user, _) = await _identity.CurrentAsync(token, cancellationToken).ConfigureAwait(false);
		if (user is null)
		{
			return false;
		}

		var uri = new Uri($"{_firebase.Documents}/devices/{Uri.EscapeDataString(user.DeviceId)}?updateMask.fieldPaths={field}");
		var (_, status) = await SendAsync(
			HttpMethod.Patch,
			uri,
			user.IdToken,
			new Dictionary<string, object>(StringComparer.Ordinal) { ["fields"] = fields },
			cancellationToken).ConfigureAwait(false);

		return status is { } arrived && IsSuccess(arrived);
	}

	/// <summary>
	/// One request, and its answer. A null status means it didn't arrive.
	///
	/// <para>Only the path reaches the log: the query holds the API key, and a
	/// request body here can hold a password or a token.</para>
	/// </summary>
	public async Task<(JsonElement? Json, HttpStatusCode? Status)> SendAsync(
		HttpMethod method,
		Uri uri,
		string? bearer,
		object? body,
		CancellationToken cancellationToken)
	{
		try
		{
			using var request = new HttpRequestMessage(method, uri)
			{
				Content = body is null ? null : JsonContent.Create(body, options: JsonOptions),
			};

			if (!string.IsNullOrEmpty(bearer))
			{
				request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
			}

			using var response = await _http.SendAsync(request, cancellationToken).ConfigureAwait(false);
			var json = await FirebaseHttp.ReadAsync(response, cancellationToken).ConfigureAwait(false);

			if (!response.IsSuccessStatusCode)
			{
				Log.Warning(
					"{Method} {Path} refused with {Status}: {Code}",
					method.Method,
					uri.AbsolutePath,
					(int)response.StatusCode,
					json is null ? string.Empty : FirebaseHttp.ErrorMessage(json.Value));
			}

			return (json, response.StatusCode);
		}
		catch (Exception e) when (FirebaseHttp.IsTransport(e))
		{
			Log.Debug(e, "{Method} {Path} did not arrive", method.Method, uri.AbsolutePath);

			return (null, null);
		}
	}

	public static bool IsSuccess(HttpStatusCode status) => (int)status is >= 200 and < 300;

	/// <summary>
	/// What a refusal means to a handset.
	///
	/// <para>The rules answer the same way for a revoked device and a taken-over
	/// one, and both mean sign in again. Firebase can't tell this phone that the
	/// member has gone, as Fellowship's 403 does, because it doesn't know
	/// who they are.</para>
	/// </summary>
	private static FellowshipFailure FailureFor(HttpStatusCode status) => status switch
	{
		HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => FellowshipFailure.Unauthenticated,
		_ => FellowshipFailure.Server,
	};
}

/// <summary>What a callable function answered.</summary>
internal readonly record struct Called
{
	/// <summary>False when the request never got there.</summary>
	public bool Arrived { get; init; }

	public bool Succeeded { get; init; }

	public JsonElement Result { get; init; }

	/// <summary>The function's <c>details.reason</c>, which is what code may act on.</summary>
	public string Reason { get; init; }

	/// <summary>The function's own sentence, written to be read by a member.</summary>
	public string Message { get; init; }

	public string Words(string otherwise) => string.IsNullOrEmpty(Message) ? otherwise : Message;
}
