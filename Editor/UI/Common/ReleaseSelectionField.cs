using System;
using System.Collections.Generic;
using System.Text;
using Cysharp.Threading.Tasks;
using Nox.CCK.Convertors;
using Nox.Network.Assets;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UIElements;

namespace Nox.Assets.Editor {
	/// <summary>
	/// Release picker of the publisher: a single button showing the release about to be published, which
	/// opens a popup listing the releases the asset already carries — with a search field and, on its right,
	/// a button starting a new one.
	/// <para>
	/// The list is read each time the popup opens (<see cref="Releases"/>): a release published from
	/// another editor shows up without refreshing the panel. The field itself knows nothing about versions —
	/// the panel applies the picked release and computes the next one — so the same field serves every asset
	/// kind.
	/// </para>
	/// </summary>
	public class ReleaseSelectionField : VisualElement {
		private readonly Button _button;

		/// <summary>Guards against a second popup while the first list is still loading.</summary>
		private bool _opening;

		public ReleaseSelectionField() {
			style.flexDirection = FlexDirection.Row;

			_button = new Button(() => OpenAsync().Forget()) { text = "-" };
			_button.AddToClassList("large");
			_button.style.flexGrow       = 1;
			_button.style.unityTextAlign = TextAnchor.MiddleLeft;
			Add(_button);
		}

		/// <summary>
		/// Releases listed by the popup, read each time it opens and again when the search text changes. The
		/// text is handed to the node as its <c>query</c>: the release route filters on it.
		/// </summary>
		public Func<string, UniTask<IAssetRelease[]>> Releases { get; set; }

		/// <summary>Language key used to describe a release in the list (falls back to its version).</summary>
		public Func<IAssetRelease, string> Describe { get; set; }

		/// <summary>Text of the button, i.e. the release about to be published.</summary>
		public string Text {
			get => _button.text;
			set => _button.text = value;
		}

		/// <summary>Raised when the author picks a release of the list.</summary>
		public readonly UnityEvent<IAssetRelease> ReleaseSelected = new();

		/// <summary>Raised when the author asks for a new release instead of an existing one.</summary>
		public readonly UnityEvent CreateRequested = new();

		private async UniTask OpenAsync() {
			if (_opening || !enabledSelf)
				return;

			_opening = true;

			var popup = new Popup(this);
			UnityEditor.PopupWindow.Show(_button.worldBound, popup);

			try {
				popup.SetReleases(await LoadAsync(string.Empty));
			} catch (Exception exception) {
				popup.SetState(exception.Message);
			} finally {
				_opening = false;
			}
		}

		/// <summary>Releases matching <paramref name="query"/>: the node searches them when it can.</summary>
		internal async UniTask<IAssetRelease[]> LoadAsync(string query) {
			var releases = Releases != null
				? await Releases(query ?? string.Empty)
				: Array.Empty<IAssetRelease>();

			return releases ?? Array.Empty<IAssetRelease>();
		}

		/// <summary>Label of a release: its version, its channel and its title, unless the panel overrides it.</summary>
		private string DescribeRelease(IAssetRelease release) {
			if (release == null)
				return string.Empty;

			var described = Describe?.Invoke(release);

			if (!string.IsNullOrEmpty(described))
				return described;

			var text = new StringBuilder(release.Name);

			if (release.Channel is not (AssetChannel.Unknown or AssetChannel.Stable))
				text.Append(" · ").Append(release.Channel);

			var title = release.Title?.Resolve();

			if (!string.IsNullOrEmpty(title))
				text.Append(" — ").Append(title);

			return text.ToString();
		}

		/// <summary>Searchable list of the releases, with the button creating a new one.</summary>
		private sealed class Popup : PopupWindowContent {
			private const float RowHeight = 22f;

			private readonly ReleaseSelectionField _field;
			private readonly List<IAssetRelease>   _releases = new();

			private VisualElement _list;
			private Label         _state;

			/// <summary>Incremented per search: an answer whose token is outdated is dropped.</summary>
			private int _request;

			public Popup(ReleaseSelectionField field)
				=> _field = field;

			public override Vector2 GetWindowSize()
				=> new(360f, Mathf.Clamp((_releases.Count * (RowHeight + 2f)) + 72f, 96f, 420f));

			public override void OnGUI(Rect rect) { }

			public override VisualElement CreateGUI() {
				var root = new VisualElement {
					style = { flexGrow = 1, paddingTop = 6, paddingBottom = 6, paddingLeft = 8, paddingRight = 8 }
				};

				// Search field takes the room, the create button keeps its own: flex-1 / flex-0.
				var header = new VisualElement {
					style = { flexDirection = FlexDirection.Row, alignItems = Align.Center, marginBottom = 6 }
				};

				var search = new ToolbarSearchField { style = { flexGrow = 1, flexShrink = 1 } };
				header.Add(search);

				var create = new Button(() => {
					editorWindow?.Close();
					_field.CreateRequested.Invoke();
				}) {
					text  = AssetLocalization.Text("assets.publisher.release.create"),
					style = { flexGrow = 0, flexShrink = 0, marginLeft = 4 }
				};
				header.Add(create);

				root.Add(header);

				_state = new Label(AssetLocalization.Text("assets.publisher.release.fetching")) {
					style = { opacity = 0.7f }
				};
				root.Add(_state);

				_list = new ScrollView { style = { flexGrow = 1, display = DisplayStyle.None } };
				root.Add(_list);

				search.RegisterValueChangedCallback(evt => Search(evt.newValue));

				Rebuild();

				return root;
			}

			/// <summary>
			/// Asks the node for the releases matching <paramref name="query"/>. A short delay keeps a typed
			/// sentence from sending one request per character; the list stays as it is meanwhile.
			/// </summary>
			private void Search(string query) {
				if (_list == null)
					return;

				var token = ++_request;

				_list.schedule.Execute(() => Reload(query, token)).StartingIn(250);
			}

			private async void Reload(string query, int token) {
				try {
					var releases = await _field.LoadAsync(query);

					// A later search answered first: its results are the ones to show.
					if (token != _request)
						return;

					SetReleases(releases, query);
				} catch (Exception exception) {
					if (token == _request)
						SetState(exception.Message);
				}
			}

			/// <summary>Fills the list once the panel has read the releases.</summary>
			public void SetReleases(IAssetRelease[] releases, string query = null) {
				_releases.Clear();

				if (releases != null)
					_releases.AddRange(releases);

				var empty = releases is not { Length: > 0 };

				if (_state != null) {
					_state.style.display = empty ? DisplayStyle.Flex : DisplayStyle.None;

					if (empty)
						_state.text = string.IsNullOrEmpty(query)
							? AssetLocalization.Text("assets.publisher.release.none")
							: AssetLocalization.Text("assets.publisher.release.no_match");
				}

				Rebuild();
				editorWindow?.Repaint();
			}

			/// <summary>Shows a message instead of the list (the node did not answer).</summary>
			public void SetState(string message) {
				if (_state == null)
					return;

				_state.text          = message ?? string.Empty;
				_state.style.display = DisplayStyle.Flex;

				if (_list != null)
					_list.style.display = DisplayStyle.None;
			}

			private void Rebuild() {
				if (_list == null)
					return;

				_list.Clear();

				foreach (var release in _releases) {
					var text   = _field.DescribeRelease(release);
					var picked = release;

					var row = new Button(() => {
						editorWindow?.Close();
						_field.ReleaseSelected.Invoke(picked);
					}) {
						text  = text,
						style = {
							height         = RowHeight,
							unityTextAlign = TextAnchor.MiddleLeft
						}
					};

					_list.Add(row);
				}

				_list.style.display = _releases.Count > 0 ? DisplayStyle.Flex : DisplayStyle.None;
			}
		}
	}
}
