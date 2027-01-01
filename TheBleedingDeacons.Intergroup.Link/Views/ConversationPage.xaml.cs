using TheBleedingDeacons.Intergroup.Link.Services.Interfaces;
using TheBleedingDeacons.Intergroup.Link.ViewModels;

namespace TheBleedingDeacons.Intergroup.Link.Views;

public partial class ConversationPage : ContentPage
{
	private readonly ConversationViewModel _viewModel;
	private readonly ICompactScreens _screens;

	public ConversationPage(ConversationViewModel viewModel, ICompactScreens screens)
	{
		InitializeComponent();

		_viewModel = viewModel;
		_screens = screens;
		BindingContext = viewModel;
	}

	/// <summary>
	/// Load on appearing rather than in the constructor.
	/// </summary>
	/// <remarks>
	/// The id arrives through <c>ApplyQueryAttributes</c>, which Shell
	/// calls after the page is constructed and before it appears — so a
	/// constructor load would run with no id and find nothing. Every time,
	/// not once: coming back from sending a reply should show the reply.
	/// </remarks>
	protected override async void OnAppearing()
	{
		base.OnAppearing();

		await _viewModel.LoadAsync();
	}

	private static async void OnReplyClicked(object? sender, EventArgs e)
	{
		if (sender is Element { BindingContext: ConversationItem item })
		{
			await ConversationViewModel.ReplyAsync(item);
		}
	}

	private static async void OnForwardClicked(object? sender, EventArgs e)
	{
		if (sender is Element { BindingContext: ConversationItem item })
		{
			await ConversationViewModel.ForwardAsync(item);
		}
	}

	/// <summary>
	/// Ask, then delete this phone's copy.
	/// </summary>
	/// <remarks>
	/// The confirmation says what it does not do, as Clear messages' does:
	/// "delete" reads to most people as "take it back", and a member who
	/// believed they had recalled something would be worse off than one
	/// who never pressed the button. Back to the list when nothing is left
	/// to show.
	/// </remarks>
	private async void OnDeleteClicked(object? sender, EventArgs e)
	{
		if (sender is not Element { BindingContext: ConversationItem item })
		{
			return;
		}

		var confirmed = await DisplayAlertAsync(
			"Delete this message?",
			_screens.Say(
				"This deletes it from this phone. It will not come back unless Link is uninstalled and installed again. "
					+ "It does not unsend anything — "
					+ "everyone else still has their copy, and the intergroup keeps its own record.",
				"It won't come back unless you reinstall Link. "
					+ "Nothing is unsent: everyone else keeps their copy, and the intergroup its record."),
			"Delete",
			"Keep it");

		if (!confirmed)
		{
			return;
		}

		if (!await _viewModel.DeleteAsync(item))
		{
			await Shell.Current.GoToAsync("..");
		}
	}
}
