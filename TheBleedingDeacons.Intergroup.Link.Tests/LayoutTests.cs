using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using TheBleedingDeacons.Intergroup.Link.Services.Interfaces;
using Xunit;

namespace TheBleedingDeacons.Intergroup.Link.Tests;

/// <summary>
/// The two layouts the pages are drawn with, full and compact. A dynamic
/// resource that is missing says nothing at all: the control is drawn with no
/// words or no padding. So the keys are held to each other, and to the pages,
/// here. Read as files, as <see cref="AutomationIdTests"/> reads them.
/// </summary>
public sealed class LayoutTests
{
	private static readonly XNamespace X = "http://schemas.microsoft.com/winfx/2009/xaml";

	private static readonly string Folder = Path.Combine(AppContext.BaseDirectory, "Xaml");

	private static readonly Dictionary<string, XElement> Full = Load("FullLayout.xaml");

	private static readonly Dictionary<string, XElement> Compact = Load("CompactLayout.xaml");

	[Fact]
	public void BothLayoutsHaveTheSameKeysOfTheSameKinds() =>
		Assert.Equal(Kinds(Full), Kinds(Compact));

	[Fact]
	public void EveryKeyIsUsedByAPage()
	{
		var used = Pages().SelectMany(Asked).ToHashSet(StringComparer.Ordinal);

		Assert.Empty(Full.Keys.Where(key => !used.Contains(key)));
	}

	/// <summary>Anything a page asks for that is not a colour or a font role has to be in the layouts.</summary>
	[Fact]
	public void EveryPageAsksOnlyForWhatIsPublished()
	{
		var palette = Models.LinkPalette.For(Models.LinkStyle.LinkBlue, apple: false, dark: false)
			.Roles()
			.SelectMany(role => new[] { role.Key, role.Key + "Brush" })
			.ToHashSet(StringComparer.Ordinal);

		var missing = Pages()
			.SelectMany(page => Asked(page).Select(key => (Page: Path.GetFileName(page), Key: key)))
			.Where(x => !palette.Contains(x.Key) && !Full.ContainsKey(x.Key))
			.Select(x => $"{x.Key} in {x.Page}");

		Assert.Empty(missing);
	}

	[Fact]
	public void CompactWordsAreShorter()
	{
		var longer = Full
			.Where(x => x.Value.Name.LocalName == "String" && Compact[x.Key].Value.Length > x.Value.Value.Length)
			.Select(x => x.Key)

			// A placeholder there stands in for the label over the box.
			.Where(key => key != "ComposeSearchWords");

		Assert.Empty(longer);
	}

	/// <summary>44 is the least a thumb can be expected to hit, and the least Link's button styles allow.</summary>
	[Fact]
	public void CompactButtonsCanStillBeHit() =>
		Assert.All(
			Compact.Where(x => x.Key.EndsWith("ButtonHeight", StringComparison.Ordinal)),
			x => Assert.InRange(double.Parse(x.Value.Value, CultureInfo.InvariantCulture), 44, 60));

	[Fact]
	public void WordsChosenInCodeFollowTheSwitch()
	{
		Assert.Equal("the long way", new Screens { Enabled = false }.Say("the long way", "short"));
		Assert.Equal("short", new Screens { Enabled = true }.Say("the long way", "short"));
	}

	private static Dictionary<string, XElement> Load(string file) =>
		XDocument.Load(Path.Combine(Folder, file)).Root!.Elements()
			.ToDictionary(e => (string)e.Attribute(X + "Key")!, StringComparer.Ordinal);

	private static IEnumerable<string> Kinds(Dictionary<string, XElement> layout) =>
		layout.Select(x => $"{x.Key}: {x.Value.Name.LocalName} {(string?)x.Value.Attribute("TargetType")}").Order(StringComparer.Ordinal);

	private static IEnumerable<string> Pages() => Directory.EnumerateFiles(Folder, "*Page.xaml");

	private static IEnumerable<string> Asked(string page) =>
		Regex.Matches(File.ReadAllText(page), @"(?<==""[^""]*)\{DynamicResource (\w+)\}", RegexOptions.None, TimeSpan.FromSeconds(5))
			.Select(m => m.Groups[1].Value);

	private sealed class Screens : ICompactScreens
	{
		public bool Enabled { get; set; }
	}
}
