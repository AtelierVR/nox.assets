// Editor-only helper: it hooks Selection, the hierarchy and the scene openings, and it is the base of
// the editor-side AvatarDescriptorHelper / WorldDescriptorHelper. It lives in the CCK assembly, which is
// compiled for players too, so the whole file is guarded (UnityEditor does not exist there).
#if UNITY_EDITOR
using System;
using System.Linq;
using Nox.CCK.Utils;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Events;

namespace Nox.Assets {
	/// <summary>
	/// Base helper for tracking the currently selected publishable asset descriptor
	/// (world, avatar, portal...). Provides the shared pattern used by
	/// <see cref="AvatarDescriptorHelper"/> and <see cref="WorldDescriptorHelper"/>:
	/// a <c>Current</c> reference, a <c>OnSelected</c> event, selection/hierarchy tracking,
	/// and a <c>Candidates()</c> list for the publisher.
	/// </summary>
	/// <typeparam name="T">The concrete descriptor type (must be a <see cref="MonoBehaviour"/>
	/// implementing <see cref="IAssetDescriptor"/>).</typeparam>
	public abstract class AssetDescriptorHelper<T> where T : MonoBehaviour, IAssetDescriptor {
		/// <summary>Currently selected descriptor, or <c>null</c>.</summary>
		public static T Current { get; private set; }

		/// <summary>Raised when <see cref="Current"/> changes.</summary>
		public static readonly UnityEvent<T> OnSelected = new();

		private static bool _tracking;

		internal static void Initialize() {
			if (_tracking) return;
			_tracking = true;
			Selection.selectionChanged += OnSelectionChanged;
			EditorApplication.hierarchyChanged += Find;
			EditorSceneManager.sceneOpened += (_, _) => ForceFind();
			EditorSceneManager.activeSceneChangedInEditMode += (_, _) => ForceFind();
			Find();
		}

		private static void OnSelectionChanged() {
			if (!Selection.activeGameObject) return;
			var descriptor = Selection.activeGameObject.GetComponent<T>();
			if (!descriptor)
				descriptor = Selection.activeGameObject.GetComponentInParent<T>();
			if (descriptor && descriptor != Current)
				SetCurrent(descriptor);
		}

		public static void ForceFind() {
			SetCurrent(null);
			Find();
		}

		public static void Find() {
			try {
				if (Current != null && Current && Current.gameObject.activeInHierarchy) return;
				var active = ComponentExtension.Find<T>(FindObjectsInactive.Exclude)
					.Where(d => d && d.gameObject.activeInHierarchy)
					.ToArray();
				SetCurrent(active.Length > 0 ? active[0] : null);
			} catch {
				SetCurrent(null);
			}
		}

		/// <summary>
		/// Descriptors that can be published (alive and active): the selector of the publisher
		/// lists them.
		/// </summary>
		public static T[] Candidates() {
			try {
				return ComponentExtension.Find<T>(FindObjectsInactive.Include)
					.Where(d => d && d.gameObject.activeInHierarchy)
					.ToArray();
			} catch {
				return Array.Empty<T>();
			}
		}

		private static void SetCurrent(T descriptor) {
			if (ReferenceEquals(Current, descriptor)) return;
			var previous = Current;
			Current = descriptor;
			if (previous != null && !ReferenceEquals(previous, descriptor))
				OnSelected?.Invoke(null);
			if (descriptor != null)
				OnSelected?.Invoke(descriptor);
		}
	}
}
#endif
