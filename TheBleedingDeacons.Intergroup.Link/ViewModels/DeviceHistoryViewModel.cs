using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using TheBleedingDeacons.Intergroup.Link.Models;
using TheBleedingDeacons.Intergroup.Link.Services;

namespace TheBleedingDeacons.Intergroup.Link.ViewModels;

/// <summary>
/// Every change to the member's devices, newest first. See <see cref="DeviceChanges"/>.
///
/// <para><b>Read-only, on purpose.</b> Link can't remove another phone from the
/// account: a phone that could would be what a stolen phone used first. The
/// intergroup's admins can, so the page ends by saying to contact them.</para>
/// </summary>
public sealed partial class DeviceHistoryViewModel : ObservableObject
{
	private readonly DeviceChanges _devices;

	public DeviceHistoryViewModel(DeviceChanges devices)
	{
		_devices = devices;
	}

	public ObservableCollection<DeviceChangeRow> Changes { get; } = [];

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(IsEmpty))]
	private bool _busy;

	/// <summary>The record couldn't be read: offline, or this phone has been signed out.</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(IsEmpty))]
	private bool _unavailable;

	public bool IsEmpty => !Busy && !Unavailable && Changes.Count == 0;

	public async Task LoadAsync()
	{
		Busy = true;

		try
		{
			var changes = await _devices.HistoryAsync().ConfigureAwait(true);

			Unavailable = changes is null;
			Changes.Clear();

			foreach (var change in changes ?? [])
			{
				Changes.Add(new DeviceChangeRow(change, TimeZoneInfo.Local, CultureInfo.CurrentCulture));
			}
		}
		finally
		{
			Busy = false;
			OnPropertyChanged(nameof(IsEmpty));
		}
	}
}

/// <summary>One line of the history, in words.</summary>
public sealed class DeviceChangeRow(DeviceChange change, TimeZoneInfo zone, CultureInfo culture)
{
	public string Headline { get; } = change.Headline;

	/// <summary>The kind of phone and how it was proved, and "this phone" where it is.</summary>
	public string Detail { get; } = change.IsThisPhone
		? string.Join(" · ", new[] { "This phone", change.Detail }.Where(part => part.Length > 0))
		: change.Detail;

	public string When { get; } = change.When(zone, culture);

	/// <summary>Shown in the warning colour: made by an admin, or a takeover that didn't prove its key.</summary>
	public bool StandsOut { get; } = change.Actor == "site" || change.KeyProved == false;
}
