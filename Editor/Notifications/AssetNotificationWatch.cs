using System;
using UnityEditor;
using UnityEngine.Events;

namespace Nox.Assets.Editor {
	/// <summary>
	/// Re-runs a module check when it can have something new to say: the asset the panel works on changed
	/// (the helper of that asset type raises <c>Selected</c>), the scene hierarchy changed — and, when
	/// <c>watchProperties</c> is set, when a component property is edited or a value is dragged in the
	/// viewport, which raises neither of the two.
	/// <para>
	/// Everything goes through <see cref="Func{T}"/> re-reading the current asset instead of the argument
	/// of the event: a check always works on what is selected now, and one watcher serves every check of a
	/// package without knowing how that package resolves its asset.
	/// </para>
	/// </summary>
	public sealed class AssetNotificationWatch<T> : IDisposable where T : class {
		private readonly UnityEvent<T> _selected;
		private readonly Func<T>       _current;
		private readonly Action<T>     _update;
		private readonly bool          _watchProperties;
		private          bool          _queued;

		/// <summary>
		/// Starts watching. <paramref name="update"/> runs once right away, so an entry is right even
		/// before the author selects anything or touches the scene.
		/// </summary>
		public AssetNotificationWatch(
			UnityEvent<T> selected,
			Func<T> current,
			Action<T> update,
			bool watchProperties = false
		) {
			_selected        = selected;
			_current         = current;
			_update          = update;
			_watchProperties = watchProperties;

			if (_selected != null)
				_selected.AddListener(OnSelected);
			EditorApplication.hierarchyChanged += OnSceneChanged;

			if (_watchProperties)
				ObjectChangeEvents.changesPublished += OnChangesPublished;

			Refresh();
		}

		public void Dispose() {
			if (_selected != null)
				_selected.RemoveListener(OnSelected);
			EditorApplication.hierarchyChanged -= OnSceneChanged;

			if (_watchProperties)
				ObjectChangeEvents.changesPublished -= OnChangesPublished;

			if (_queued)
				EditorApplication.delayCall -= Refresh;
		}

		private void OnSelected(T asset)
			=> Refresh();

		private void OnSceneChanged()
			=> Refresh();

		private void Refresh() {
			_queued = false;
			_update?.Invoke(_current());
		}

		/// <summary>
		/// A property edit is not a structural change: the checks reading serialized fields (an offset, a
		/// list of layers...) only learn about it here. The burst of events a drag produces is coalesced into
		/// one update.
		/// </summary>
		private void OnChangesPublished(ref ObjectChangeEventStream stream) {
			for (var i = 0; i < stream.length; i++) {
				if (stream.GetEventType(i) is not (ObjectChangeKind.ChangeGameObjectOrComponentProperties
					or ObjectChangeKind.ChangeGameObjectStructure))
					continue;

				Queue();
				return;
			}
		}

		private void Queue() {
			if (_queued)
				return;

			_queued = true;
			EditorApplication.delayCall += Refresh;
		}
	}
}
