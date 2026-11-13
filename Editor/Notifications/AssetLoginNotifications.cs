using System;
using Nox.CCK.Mods.Cores;
using Nox.CCK.Mods.Events;
using Nox.Users;

namespace Nox.Assets.Editor {
	/// <summary>
	/// Session state shared by every asset panel: an <b>info</b> entry when the user is logged in, a
	/// <b>warning</b> when they are not (a build or a publish needs a session).
	/// <para>
	/// Purely event driven: the users mod emits <c>user_update</c> on login, logout and profile refresh,
	/// which is the only moment this entry can change. <see cref="Initialize"/> is called by the editor
	/// entry point of the mod, once the APIs exist (no editor update loop, nothing to poll).
	/// </para>
	/// </summary>
	public static class AssetLoginNotifications {
		private const string Uid          = "login";
		private const string Connected    = "assets.notifications.connected";
		private const string Disconnected = "assets.notifications.disconnected";

		private static IEditorModCoreAPI  _core;
		private static EventSubscription[] _subscriptions;

		/// <summary>Last reported state (<c>null</c> until the first refresh), so the entry is written once.</summary>
		private static string _state;

		/// <summary>Starts following the session (see <see cref="Nox.Assets.Editor.Editor.OnInitializeEditor"/>).</summary>
		public static void Initialize(IEditorModCoreAPI api) {
			Dispose();

			_core = api;
			_subscriptions = new[] {
				api.EventAPI.Subscribe("user_update", _ => Refresh()),
				api.EventAPI.Subscribe("user_login", _ => Refresh()),
				api.EventAPI.Subscribe("user_logout", _ => Refresh())
			};

			Refresh();
		}

		/// <summary>Stops following the session and drops the entry (mod unloaded).</summary>
		public static void Dispose() {
			if (_core != null && _subscriptions != null)
				foreach (var subscription in _subscriptions)
					_core.EventAPI.Unsubscribe(subscription);

			_subscriptions = Array.Empty<EventSubscription>();
			_core          = null;
			_state         = null;

			AssetNotificationHelper.Remove(Uid);
		}

		/// <summary>Recomputes the entry from the current session.</summary>
		private static void Refresh() {
			var user = CurrentUser(out var known);

			// The users mod is not ready yet: « not logged in » would be a guess.
			if (!known)
				return;

			var loggedIn = user != null && !string.IsNullOrEmpty(user.Server);
			var state    = loggedIn ? "in" : "out";

			if (state == _state)
				return;

			_state = state;
			AssetNotificationHelper.Remove(Uid);

			if (!loggedIn) {
				AssetNotificationHelper.Add(AssetNotification.Global(
					Uid,
					AssetNotificationType.Warning,
					new[] { Disconnected }
				));
				return;
			}

			var name = string.IsNullOrEmpty(user.Display) ? user.Username : user.Display;
			AssetNotificationHelper.Add(AssetNotification.Global(
				Uid,
				AssetNotificationType.Info,
				new[] { Connected, name, user.Server }
			));
		}

		/// <summary>
		/// Current user, <paramref name="known"/> telling whether the users mod could answer at all (it is
		/// not loaded yet otherwise) — a null user with <c>known</c> means « logged out ».
		/// </summary>
		private static ICurrentUser CurrentUser(out bool known) {
			try {
				var users = _core?.ModAPI.GetMod("users")?.GetInstance<IUserAPI>();
				known = users != null;
				return users?.Current;
			} catch {
				// The users mod may be unloading: no answer rather than an exception.
				known = false;
				return null;
			}
		}
	}
}
