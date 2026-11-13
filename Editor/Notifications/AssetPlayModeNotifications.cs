using System.Collections.Generic;
using UnityEditor;

namespace Nox.Assets.Editor {
	/// <summary>
	/// Play-mode warning every asset kind shares (it used to be one class per mod). A kind registers
	/// itself once with its name. Editing an asset in Play mode always loses the changes when leaving
	/// it, so the entry is reported as an <see cref="AssetNotificationType.Error"/>: the panels block
	/// the publish while it is present.
	/// </summary>
	public static class AssetPlayModeNotifications {
		private const string State       = "play_mode";
		private const string ContentKey  = "assets.notifications.play_mode";

		/// <summary>Registered asset kinds, with the severity of their notification.</summary>
		private static readonly List<string> Kinds = new();

		[InitializeOnLoadMethod]
		private static void Initialize()
			=> EditorApplication.playModeStateChanged += OnPlayModeStateChanged;

		/// <summary>Declares an asset kind (<c>avatar</c>, <c>world</c>...).</summary>
		public static void Register(string kind) {
			if (string.IsNullOrEmpty(kind))
				return;

			Kinds.Remove(kind);
			Kinds.Add(kind);
		}

		private static void OnPlayModeStateChanged(PlayModeStateChange state) {
			if (state == PlayModeStateChange.EnteredEditMode) {
				foreach (var kind in Kinds)
					AssetNotificationHelper.Remove(Uid(kind));
				return;
			}

			if (state != PlayModeStateChange.ExitingEditMode)
				return;

			foreach (var kind in Kinds) {
				var uid = Uid(kind);
				if (AssetNotificationHelper.Has(uid))
					continue;

				AssetNotificationHelper.Add(new AssetNotification(
					uid,
					AssetNotificationType.Error,
					new[] { ContentKey, kind },
					null,
					kind
				));
			}
		}

		private static string Uid(string kind)
			=> $"{kind}.{State}";
	}
}
