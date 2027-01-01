namespace TheBleedingDeacons.Intergroup.Link.UiTests.Driver;

/// <summary>Reading the screen, on a dump kept here. These need no device.</summary>
public sealed class ScreenDumpTests
{
	// Two rows with the same ids, as every list in the app has.
	private const string Rows = """
		<?xml version='1.0' encoding='UTF-8' standalone='yes' ?><hierarchy rotation="1">
		<node class="android.widget.FrameLayout" resource-id="" text="" package="x" bounds="[0,0][1000,600]">
		  <node class="android.widget.FrameLayout" resource-id="x:id/Row" text="" bounds="[0,0][1000,100]">
		    <node class="android.view.ViewGroup" resource-id="" text="" bounds="[0,0][500,100]">
		      <node class="android.widget.TextView" resource-id="x:id/RowName" text="Jo R" bounds="[0,0][500,100]" enabled="true"/></node>
		    <node class="android.widget.Button" resource-id="x:id/RowEdit" text="Edit" bounds="[500,0][600,100]" enabled="true"/></node>
		  <node class="android.widget.FrameLayout" resource-id="x:id/Row" text="" bounds="[0,100][1000,200]">
		    <node class="android.widget.TextView" resource-id="x:id/RowName" text="Sam T" bounds="[0,100][500,200]" enabled="true"/>
		    <node class="android.widget.Button" resource-id="x:id/RowEdit" text="Edit" bounds="[500,100][600,200]" enabled="false"/></node>
		  <node class="android.widget.Switch" resource-id="x:id/Hidden" text="" bounds="[0,0][0,0]" checked="true"/>
		</node></hierarchy>UI hierchary dumped to: /dev/tty
		""";

	private static ScreenDump Screen => ScreenDump.Parse(Rows) ?? throw new InvalidOperationException("The rows could not be read.");

	[Fact]
	public void An_id_is_read_without_its_package()
	{
		Assert.Equal("Edit", Screen.Find("RowEdit")?.Text);
	}

	[Theory]
	[InlineData("Jo R", 50, true)]
	[InlineData("Sam T", 150, false)]
	public void A_button_is_found_in_the_row_that_has_the_text(string name, int y, bool enabled)
	{
		var button = Screen.FindBeside(name, "RowEdit");

		Assert.NotNull(button);
		Assert.Equal(y, button.CentreY);
		Assert.Equal(enabled, button.Enabled);
	}

	[Fact]
	public void A_text_in_no_row_finds_no_button()
	{
		// A heading beside both rows is nearer to neither, so guessing one is wrong.
		var dump = Rows.Replace(
			"<node class=\"android.widget.Switch\"",
			"<node class=\"android.widget.TextView\" text=\"Heading\" bounds=\"[0,300][9,309]\"/><node class=\"android.widget.Switch\"",
			StringComparison.Ordinal);

		var screen = ScreenDump.Parse(dump);

		Assert.NotNull(screen);
		Assert.Null(screen.FindBeside("Heading", "RowEdit"));
		Assert.Null(Screen.FindBeside("Nobody", "RowEdit"));
	}

	[Fact]
	public void Something_with_no_size_is_not_on_the_screen()
	{
		Assert.Null(Screen.Find("Hidden"));
	}

	[Theory]
	[InlineData("ERROR: could not get idle state.")]
	[InlineData("")]
	public void A_screen_still_moving_is_no_answer(string output)
	{
		Assert.Null(ScreenDump.Parse(output));
	}

	[Fact]
	public void Typed_text_is_quoted_for_the_device_s_shell()
	{
		Assert.Equal("'Pat%sN'", Phone.Quote("Pat N"));
		Assert.Throws<ArgumentException>(() => Phone.Quote("it's"));
	}

	[Fact]
	public void The_box_in_a_search_bar_is_found_from_the_bar()
	{
		const string search = """
			<?xml version='1.0'?><hierarchy rotation="0">
			<node class="android.widget.SearchView" resource-id="x:id/Search" text="" bounds="[0,0][900,100]">
			  <node class="android.widget.AutoCompleteTextView" resource-id="android:id/search_src_text" text="Jo" bounds="[100,0][900,100]"/>
			</node></hierarchy>
			""";

		Assert.Equal("Jo", ScreenDump.Parse(search)?.Find("Search")?.Box?.Text);
		Assert.Null(Screen.Find("RowEdit")?.Box);
	}
}
