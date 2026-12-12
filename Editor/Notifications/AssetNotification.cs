using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor.UIElements;
using UnityEngine.Events;

namespace Nox.Assets.Editor {
	/// <summary>
	/// Editor notifications shared by every asset type: one list of messages (errors, warnings,
	/// info, success), each addressed by a UID so an inspector can replace or remove its own entries
	/// without touching the others.
	/// <para>
	/// A UID may end with <c>*</c> to address a family (<c>mesh.rw.*</c> removes every
	/// <c>mesh.rw.</c> entry). The editor blocks a publish/build while an error is present
	/// (see <see cref="Allowed"/>).
	/// </para>
	/// </summary>
	public static class AssetNotificationHelper {
		public static readonly UnityEvent<AssetNotification[]> OnNotificationsChanged = new();
		public static readonly List<AssetNotification>         Notifications          = new();

		/// <summary><c>false</c> when an error is pending, i.e. when the asset cannot be published.</summary>
		public static bool Allowed
			=> !Notifications.Exists(n => n.Type == AssetNotificationType.Error);

		public static void Add(AssetNotification notification) {
			Notifications.Add(notification);
			Changed();
		}

		public static void Remove(AssetNotification notification) {
			Notifications.Remove(notification);
			Changed();
		}

		public static void Remove(string uid) {
			foreach (var notification in GetMany(uid))
				Notifications.Remove(notification);
			Changed();
		}

		public static AssetNotification Get(string uid)
			=> Notifications.Find(n => n.Uid == uid);

		public static List<AssetNotification> GetMany(string uid)
			=> uid.StartsWith("*")
				? Notifications.FindAll(n => n.Uid.EndsWith(uid[1..]))
				: uid.EndsWith("*")
					? Notifications.FindAll(n => n.Uid.StartsWith(uid[..^1]))
					: Notifications.FindAll(n => n.Uid == uid);

		public static bool Has(string uid)
			=> GetMany(uid).Count > 0;

		/// <summary>
		/// Entries ordered by severity — errors first, then warnings, then information — so a panel always
		/// shows what blocks the build above what is only worth knowing. Entries of the same severity keep
		/// the order they were added in (<see cref="Enumerable.OrderBy{TSource,TKey}(IEnumerable{TSource},Func{TSource,TKey})"/> is stable).
		/// <para>
		/// <paramref name="kind"/> keeps the entries about the kind of asset the panel works on (plus the
		/// global ones): a world problem has no business showing up in the avatar publisher.
		/// </para>
		/// </summary>
		public static IOrderedEnumerable<AssetNotification> Sorted(string kind, IEnumerable<AssetNotification> notifications = null)
			=> (notifications ?? Notifications)
				.Where(notification => notification != null)
				.Where(notification => notification.IsFor(kind))
				.OrderBy(notification => notification.Type.Severity());

		public static void Clear() {
			Notifications.Clear();
			Changed();
		}

		/// <summary>Adds the notification, or replaces the one carrying the same instance.</summary>
		public static void Set(AssetNotification notification) {
			Notifications.Remove(notification);
			Notifications.Add(notification);
			Changed();
		}

		/// <summary>
		/// Starts a batch: the panels are notified once, by <see cref="EndBatch"/>, instead of after every
		/// entry. A scan adds one notification per element, so the per-element rebuild was O(n²) and was
		/// what made the scan crawl.
		/// </summary>
		public static void BeginBatch()
			=> _batch++;

		public static void EndBatch() {
			if (_batch > 0)
				_batch--;

			if (_batch == 0)
				Changed();
		}

		private static int _batch;

		private static void Changed() {
			if (_batch > 0)
				return;

			OnNotificationsChanged?.Invoke(Notifications.ToArray());
		}
	}

	/// <summary>
	/// Values of <see cref="AssetNotification.Kind"/>. Only the global scope is defined here: the kinds of
	/// the asset types are their <c>Panel</c> ids (<c>avatar</c>, <c>world</c>...), declared by the packages
	/// that own them.
	/// </summary>
	public static class AssetNotificationKinds {
		/// <summary>Shown by every panel: session state, Play mode, mesh import settings...</summary>
		public const string Global = null;
	}

	/// <summary>One editor message about an asset, carrying the actions the user can run from it.</summary>
	public class AssetNotification {
		public string                  Uid;
		public AssetNotificationType   Type;

		/// <summary>
		/// Asset kind the entry is about (see <see cref="AssetNotificationKinds"/>), or
		/// <see cref="AssetNotificationKinds.Global"/> when it concerns every panel.
		/// </summary>
		public string Kind;

		public string[]                 Content;
		public AssetNotificationAction[] Actions;

		public AssetNotification(
			string uid,
			AssetNotificationType type,
			string[] content,
			AssetNotificationAction[] actions = null,
			string kind = null
		) {
			Uid     = uid;
			Type    = type;
			Content = content;
			Actions = actions ?? Array.Empty<AssetNotificationAction>();
			Kind    = kind;
		}

		/// <summary>Whether a panel of <paramref name="kind"/> shows this entry (global entries show everywhere).</summary>
		public bool IsFor(string kind)
			=> string.IsNullOrEmpty(Kind) || string.IsNullOrEmpty(kind) || Kind == kind;

		/// <summary>Message of a panel of <paramref name="kind"/>, with a global scope by default.</summary>
		public static AssetNotification Global(
			string uid,
			AssetNotificationType type,
			string[] content,
			AssetNotificationAction[] actions = null
		)
			=> new(uid, type, content, actions, AssetNotificationKinds.Global);

		public override string ToString()
			=> $"{GetType().Name}[Uid={Uid}, Type={Type}, Kind={Kind}, Content={Content}]";
	}

	/// <summary>Button of a notification: a label and the callback it runs.</summary>
	public class AssetNotificationAction {
		public readonly string[]   Content;
		public readonly UnityEvent Action = new();

		public AssetNotificationAction(string[] content, UnityAction callback = null) {
			Content = content;

			if (callback != null)
				Action.AddListener(callback);
		}
	}

	public enum AssetNotificationType {
		Success,
		Warning,
		Error,
		Info
	}

	/// <summary>Bridge between the notification types of the pipeline and the UI variant of the CCK element.</summary>
	public static class AssetNotificationTypeExtension {
		/// <summary>Variant a <see cref="NotificationElement"/> shows for this type.</summary>
		public static NotificationKind ToNotificationKind(this AssetNotificationType type)
			=> type switch {
				AssetNotificationType.Success => NotificationKind.Success,
				AssetNotificationType.Warning => NotificationKind.Warning,
				AssetNotificationType.Error   => NotificationKind.Error,
				_                             => NotificationKind.Info
			};

		/// <summary>
		/// Order the panels display: what blocks the build first, what is only worth knowing last.
		/// </summary>
		public static int Severity(this AssetNotificationType type)
			=> type switch {
				AssetNotificationType.Error   => 0,
				AssetNotificationType.Warning => 1,
				AssetNotificationType.Info    => 2,
				_                             => 3
			};
	}
}
