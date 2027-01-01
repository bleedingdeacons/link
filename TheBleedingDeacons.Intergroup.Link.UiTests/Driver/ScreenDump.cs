using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace TheBleedingDeacons.Intergroup.Link.UiTests.Driver;

/// <summary>One thing on the screen, from a UI Automator dump.</summary>
public sealed partial class ScreenNode
{
	private readonly XElement _element;

	internal ScreenNode(XElement element)
	{
		_element = element;

		var bounds = Bounds().Match(Attribute("bounds"));
		if (bounds.Success)
		{
			Left = Number(bounds, 1);
			Top = Number(bounds, 2);
			Right = Number(bounds, 3);
			Bottom = Number(bounds, 4);
		}
	}

	public int Left { get; }

	public int Top { get; }

	public int Right { get; }

	public int Bottom { get; }

	public int CentreX => (Left + Right) / 2;

	public int CentreY => (Top + Bottom) / 2;

	public bool HasArea => Right > Left && Bottom > Top;

	public string Text => Attribute("text");

	/// <summary>What a screen reader says for it: how Android names its own buttons.</summary>
	public string Description => Attribute("content-desc");

	public string Package => Attribute("package");

	public bool Enabled => Attribute("enabled") == "true";

	public bool Checked => Attribute("checked") == "true";

	public bool Scrollable => Attribute("scrollable") == "true";

	public string ClassName => Attribute("class");

	/// <summary>A box whose text Android keeps to itself.</summary>
	public bool Password => Attribute("password") == "true";

	/// <summary>The box to type in: this, or the one inside it, which is how Android builds a search bar.</summary>
	public ScreenNode? Box => _element.DescendantsAndSelf("node")
		.Where(e => ((string?)e.Attribute("class"))?.EndsWith("EditText", StringComparison.Ordinal) == true
			|| (string?)e.Attribute("class") == "android.widget.AutoCompleteTextView")
		.Select(e => new ScreenNode(e))
		.FirstOrDefault();

	/// <summary>The AutomationId, without the package Android puts in front of it.</summary>
	public string Id
	{
		get
		{
			var id = Attribute("resource-id");
			var slash = id.IndexOf(":id/", StringComparison.Ordinal);
			return slash < 0 ? id : id[(slash + 4)..];
		}
	}

	internal XElement Element => _element;

	public override string ToString() => $"{ClassName} id=\"{Id}\" text=\"{Text}\"{(Description.Length > 0 ? $" ({Description})" : string.Empty)}{(Enabled ? string.Empty : " (disabled)")}";

	private string Attribute(string name) => (string?)_element.Attribute(name) ?? string.Empty;

	private static int Number(Match match, int group) =>
		int.Parse(match.Groups[group].Value, System.Globalization.CultureInfo.InvariantCulture);

	[GeneratedRegex(@"^\[(-?\d+),(-?\d+)\]\[(-?\d+),(-?\d+)\]$")]
	private static partial Regex Bounds();
}

/// <summary>Everything on the screen at one moment.</summary>
public sealed class ScreenDump
{
	private ScreenDump(IReadOnlyList<ScreenNode> nodes) => Nodes = nodes;

	public IReadOnlyList<ScreenNode> Nodes { get; }

	/// <summary>
	/// Read what <c>uiautomator dump</c> printed, or null when it printed no
	/// screen: it gives up on one that is still moving, and the caller asks again.
	/// </summary>
	public static ScreenDump? Parse(string output)
	{
		var start = output.IndexOf("<?xml", StringComparison.Ordinal);
		var end = output.LastIndexOf("</hierarchy>", StringComparison.Ordinal);
		if (start < 0 || end < start)
			return null;

		var xml = XDocument.Parse(output[start..(end + "</hierarchy>".Length)]);
		return new ScreenDump([.. xml.Descendants("node").Select(e => new ScreenNode(e)).Where(n => n.HasArea)]);
	}

	public IEnumerable<ScreenNode> ById(string id) => Nodes.Where(n => n.Id == id);

	public ScreenNode? Find(string id) => ById(id).FirstOrDefault();

	public ScreenNode? FindText(string text) => Nodes.FirstOrDefault(n => n.Text == text);

	public bool HasText(string part) => Nodes.Any(n => n.Text.Contains(part, StringComparison.Ordinal));

	/// <summary>
	/// The control with this id in the same row as some text. Rows share ids,
	/// so it is the one whose nearest common container with the text is the
	/// innermost. Null when the nearest is not nearer than the next row's:
	/// then nothing says which row it belongs to.
	/// </summary>
	public ScreenNode? FindBeside(string text, string id)
	{
		var label = Nodes.FirstOrDefault(n => n.Text == text && n.Id != id);
		if (label is null)
			return null;

		var containers = label.Element.AncestorsAndSelf().ToList();
		var ranked = ById(id)
			.Select(n => (Node: n, Distance: containers.FindIndex(c => n.Element.AncestorsAndSelf().Contains(c))))
			.OrderBy(n => n.Distance)
			.ToList();

		if (ranked.Count == 0 || (ranked.Count > 1 && ranked[0].Distance == ranked[1].Distance))
			return null;

		return ranked[0].Node;
	}

	/// <summary>What a person would read, for a failure message.</summary>
	public string Describe() => string.Join(
		Environment.NewLine,
		Nodes.Where(n => n.Text.Length > 0 || n.Id.Length > 0 || n.Description.Length > 0).Select(n => "  " + n));
}
