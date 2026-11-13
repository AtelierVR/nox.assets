using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Nox.CCK.Utils;
using UnityEditor;
using UnityEngine;

namespace Nox.Assets.Editor {
	/// <summary>
	/// What the module checks of a package share: the kind of asset they talk about (see
	/// <see cref="AssetNotification.Kind"/>) and the prefix of the generic sentences they use — the
	/// « several modules » message and the two buttons (« add the module », « select »).
	/// <para>
	/// The sentences live in the language pack of the package that owns them, so each package declares its
	/// own scope and nothing is written twice.
	/// </para>
	/// </summary>
	public sealed class AssetModuleNotificationScope {
		/// <summary>Kind of asset — the panel id (<c>world</c>, <c>avatar</c>...) the entries are for.</summary>
		public readonly string Kind;

		/// <summary>Prefix of the generic keys, e.g. <c>worlds.modules.notification</c>.</summary>
		public readonly string KeyPrefix;

		public AssetModuleNotificationScope(string kind, string keyPrefix) {
			Kind      = kind;
			KeyPrefix = keyPrefix;
		}

		/// <summary>Message of a module present several times (<c>{0}</c> = module, <c>{1}</c> = count).</summary>
		public string DuplicatedKey
			=> $"{KeyPrefix}.duplicated";

		/// <summary>Label of the button adding the missing module.</summary>
		public string AddKey
			=> $"{KeyPrefix}.action.add";

		/// <summary>Label of the button selecting the module the entry is about.</summary>
		public string SelectKey
			=> $"{KeyPrefix}.action.select";
	}

	/// <summary>
	/// Writing end of the module notifications — world modules and avatar modules alike: one entry per
	/// check, addressed by a UID, carrying the language key of its sentence (so a language change is
	/// picked up when the panel renders it) followed by the arguments of that sentence.
	/// <para>
	/// The same shape everywhere also means the same actions: select the module an entry is about, and add
	/// the module the asset is missing.
	/// </para>
	/// </summary>
	public static class AssetModuleNotification {
		/// <summary>
		/// Writes (or replaces) the entry of <paramref name="uid"/>. It never uses
		/// <see cref="AssetNotificationHelper.Set"/>, which compares the instance and would stack a new
		/// entry on every refresh.
		/// </summary>
		public static void Show(
			AssetModuleNotificationScope scope,
			string uid,
			AssetNotificationType type,
			string key,
			object[] args = null,
			params AssetNotificationAction[] actions
		) {
			Hide(uid);
			AssetNotificationHelper.Add(new AssetNotification(uid, type, Content(key, args), actions, scope.Kind));
		}

		/// <summary>Removes the entry of <paramref name="uid"/> (nothing to report any more).</summary>
		public static void Hide(string uid)
			=> AssetNotificationHelper.Remove(uid);

		/// <summary>
		/// Reports a module present several times: the <c>Check</c> of a module keeps exactly one and
		/// returns <c>false</c> with more, which blocks the build.
		/// </summary>
		public static void ShowDuplicated(
			AssetModuleNotificationScope scope,
			string uid,
			string module,
			int count,
			Component first
		)
			=> Show(
				scope,
				uid,
				AssetNotificationType.Error,
				scope.DuplicatedKey,
				new object[] { module, count },
				Select(scope, first)
			);

		/// <summary>
		/// Reports a missing module and offers to add it: the <c>Check</c> of a module adds it when the
		/// asset is checked, so it would end up there anyway — the action just does it now, in the editor.
		/// <para>
		/// <paramref name="messageKey"/> is the whole sentence of that module (what it does, why it
		/// matters), resolved by the panel when it renders the entry: the notification never bakes a
		/// translated text. <paramref name="module"/> is its first argument.
		/// </para>
		/// </summary>
		public static void ShowMissing<T>(
			AssetModuleNotificationScope scope,
			string uid,
			GameObject anchor,
			string module,
			string messageKey,
			Action refresh,
			params object[] args
		) where T : Component
			=> Show(
				scope,
				uid,
				AssetNotificationType.Warning,
				messageKey,
				args is { Length: > 0 }
					? new object[] { module }.Concat(args).ToArray()
					: new object[] { module },
				new AssetNotificationAction(new[] { scope.AddKey }, () => Add<T>(anchor, refresh))
			);

		/// <summary>
		/// Standard state of a module an asset requires: one is quiet, none is a warning with an add
		/// action, several is an error. Returns the modules found, so a check can go on with its own
		/// content (the spawns of a world, the layers of an avatar...).
		/// </summary>
		public static T[] Required<T>(
			AssetModuleNotificationScope scope,
			GameObject anchor,
			T[] modules,
			string uid,
			string module,
			string messageKey,
			Action refresh,
			params object[] args
		) where T : Component {
			if (!anchor) {
				Hide(uid);
				return modules;
			}

			switch (modules.Length) {
				case 1:
					Hide(uid);
					break;
				case 0:
					ShowMissing<T>(scope, uid, anchor, module, messageKey, refresh, args);
					break;
				default:
					ShowDuplicated(scope, uid, module, modules.Length, modules[0]);
					break;
			}

			return modules;
		}

		/// <summary>
		/// Standard state of a module an asset accepts zero or one of: several is an error (the check
		/// fails), none is fine.
		/// </summary>
		public static T[] AtMostOne<T>(
			AssetModuleNotificationScope scope,
			string uid,
			T[] modules,
			string module
		) where T : Component {
			if (modules.Length > 1)
				ShowDuplicated(scope, uid, module, modules.Length, modules[0]);
			else
				Hide(uid);

			return modules;
		}

		/// <summary>Adds the module to the anchor (undoable, and the scene is flagged) then refreshes.</summary>
		public static void Add<T>(GameObject anchor, Action refresh) where T : Component {
			if (!anchor)
				return;

			Undo.AddComponent<T>(anchor);
			anchor.MarkDirty();

			refresh?.Invoke();
		}

		/// <summary>Action that selects <paramref name="module"/>, so the author finds what is reported.</summary>
		public static AssetNotificationAction Select(AssetModuleNotificationScope scope, Component module)
			=> new(
				new[] { scope.SelectKey },
				() => {
					if (!module)
						return;

					Selection.activeGameObject = module.gameObject;
					EditorGUIUtility.PingObject(module);
				}
			);

		/// <summary>Content of an entry: the language key, then its arguments as text.</summary>
		private static string[] Content(string key, object[] args) {
			if (args is not { Length: > 0 })
				return new[] { key };

			var content = new List<string>(args.Length + 1) { key };

			foreach (var argument in args)
				content.Add(Convert.ToString(argument, CultureInfo.InvariantCulture) ?? string.Empty);

			return content.ToArray();
		}
	}
}
