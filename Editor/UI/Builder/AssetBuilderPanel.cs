using System;
using System.Collections.Generic;
using System.Linq;
using Cysharp.Threading.Tasks;
using Nox.CCK.Language;
using Nox.CCK.Utils;
using Nox.Editor.Panel;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;
using IPanel = Nox.Editor.Panel.IPanel;
using Logger = Nox.CCK.Utils.Logger;

namespace Nox.Assets.Editor {
	/// <summary>
	/// Generic builder panel: selector, notifications, platforms, output folder, build button and the
	/// progress/result overlays. The asset type only supplies an <see cref="AssetBuilderSource"/>.
	/// </summary>
	public class AssetBuilderPanel : IPanel {
		private readonly AssetBuilderSource _source;

		public AssetBuilderPanel(AssetBuilderSource source)
			=> _source = source ?? throw new ArgumentNullException(nameof(source));

		public AssetBuilderInstance Instance { get; internal set; }

		public AssetBuilderSource Source
			=> _source;

		public string[] GetPath()
			=> _source.Path;

		public IInstance[] GetInstances()
			=> Instance != null ? new IInstance[] { Instance } : Array.Empty<IInstance>();

		/// <summary>
		/// Menu entry: the path given by the mod, Title-cased (<c>avatar/builder</c> ⇒
		/// <c>Avatar/Builder</c>). The path itself stays a stable lowercase identifier.
		/// </summary>
		public string GetLabel()
			=> AssetPublisherPanel.ToMenuLabel(GetPath());

		public IInstance Instantiate(IWindow window, Dictionary<string, object> data) {
			if (Instance != null)
				throw new InvalidOperationException($"{_source.Panel}: the builder panel only supports a single instance.");

			return Instance = new AssetBuilderInstance(this, window, _source);
		}
	}

	/// <summary>One opened builder panel, built from its <see cref="AssetBuilderSource"/>.</summary>
	public class AssetBuilderInstance : IInstance {
		private const string LogTag = "AssetsBuilderUI";

		private readonly IPanel _panel;
		private readonly IWindow _window;
		private readonly AssetBuilderSource _source;

		private VisualElement _root;
		private ObjectField _selection;
		private VisualElement _notifications;
		private VisualElement _noSelection;
		private VisualElement _allGood;
		private int _notificationCount;
		private TextField _output;
		private PlatformPopupField _platforms;
		private Button _build;

		private VisualElement _buildingContainer;
		private Label _buildingStatus;
		private ProgressBar _buildingProgress;

		private VisualElement _resultContainer;
		private Label _resultSuccess;
		private Label _resultFailed;
		private Label _resultDetails;

		private bool _building;

		private const int REPRINT_INTERVAL_MS = 33;
		private float _pendingProgress;
		private string _pendingStatus;
		private bool _needReprint;
		private IVisualElementScheduledItem _reprint;

		private AssetNotification[] _pendingNotifications;
		private bool _needNotifications;

		public AssetBuilderInstance(IPanel panel, IWindow window, AssetBuilderSource source) {
			_panel = panel;
			_window = window;
			_source = source;

			AssetNotificationHelper.OnNotificationsChanged.AddListener(OnNotificationsChanged);
			EditorApplication.projectChanged += OnProjectChanged;
		}

		/// <summary>
		/// Texts are resolved by the elements, but from the language pack loaded when they were built: a
		/// reimported pack (a typo fixed in a <c>lang.asset</c>) only shows up once they are rebuilt — which is
		/// what <see cref="AssetLocalization.Refresh"/> does here.
		/// </summary>
		private void OnProjectChanged() {
			AssetLocalization.Refresh(_root);
			OnNotificationsChanged(AssetNotificationHelper.Notifications.ToArray());
			ApplyNotifications();
		}

		// --- IInstance ---------------------------------------------------------------------

		public IPanel GetPanel()
			=> _panel;

		public IWindow GetWindow()
			=> _window;

		public string GetTitle()
			=> _source.Title;

		public IToolOption[] GetOptions()
			=> _source.Options(_window);

		public void OnDestroy() {
			AssetNotificationHelper.OnNotificationsChanged.RemoveListener(OnNotificationsChanged);
			EditorApplication.projectChanged -= OnProjectChanged;
			LanguageManager.OnLanguageChanged.RemoveListener(OnLanguageChanged);

			if (_panel is AssetBuilderPanel provider)
				provider.Instance = null;
		}

		private void OnLanguageChanged(string language)
			=> AssetLocalization.Refresh(_root);

		public VisualElement GetContent() {
			if (_root != null)
				return _root;

			_root = new VisualElement { style = { flexGrow = 1 } };

			// --- Selector -------------------------------------------------------------------
			var header = new GroupBox { style = { marginLeft = 0, marginRight = 0, marginTop = 0 } };
			header.AddToClassList("p-8");
			// Rule under the selection: always visible, it closes the header section.
			header.AddToClassList("border-b");

			_selection = new ObjectField(_source.Label) {
				objectType = _source.DescriptorType,
				allowSceneObjects = true
			};
			_selection.AddToClassList("large");
			// Hides the ObjectField's own selector icon (nox.style.uss `.readonly .unity-object-field__selector`):
			// the arrow attached by AssetSelectionField is the picker.
			_selection.AddToClassList("readonly");
			_selection.value = _source.Selection;
			_selection.RegisterValueChangedCallback(evt => {
				_source.Selection = evt.newValue;
				RefreshState();
			});

			header.Add(_selection);
			AssetSelectionField.Attach(_selection, () => _source.Candidates(), null, candidate => _source.Describe(candidate));
			_root.Add(header);

			// --- Body -----------------------------------------------------------------------
			var scroll = new ScrollView { style = { flexGrow = 1 } };
			// Lets the content fill the viewport, so the empty state can be centred vertically.
			scroll.AddToClassList("scroll-full");

			_notifications = new VisualElement();
			_notifications.AddToClassList("p-8");
			scroll.Add(_notifications);

			_noSelection = new VisualElement {
				style = { flexGrow = 1, justifyContent = Justify.Center, display = DisplayStyle.None }
			};
			_noSelection.AddToClassList("p-8");

			var noSelectionTitle = AssetLocalization.Label("assets.builder.no_selection.title", _source.Label);
			noSelectionTitle.AddToClassList("text-lg");
			noSelectionTitle.AddToClassList("text-center");
			noSelectionTitle.AddToClassList("mb-8");

			var noSelectionDetail = AssetLocalization.Label("assets.builder.no_selection.detail", _source.Label.ToLowerInvariant());
			noSelectionDetail.AddToClassList("text-center");

			_noSelection.Add(noSelectionTitle);
			_noSelection.Add(noSelectionDetail);
			scroll.Add(_noSelection);

			// Nothing to report: the panel says so instead of staying blank.
			_allGood = new VisualElement {
				style = { flexGrow = 1, justifyContent = Justify.Center, display = DisplayStyle.None }
			};
			_allGood.AddToClassList("p-8");

			var allGoodTitle = AssetLocalization.Label("assets.builder.all_good.title");
			allGoodTitle.AddToClassList("text-lg");
			allGoodTitle.AddToClassList("text-center");
			allGoodTitle.AddToClassList("mb-8");

			var allGoodDetail = AssetLocalization.Label("assets.builder.all_good.detail", _source.Label.ToLowerInvariant());
			allGoodDetail.AddToClassList("text-center");

			_allGood.Add(allGoodTitle);
			_allGood.Add(allGoodDetail);
			scroll.Add(_allGood);

			_root.Add(scroll);

			// --- Footer: output folder, platforms and build (bottom of the panel) ------------
			var footer = new GroupBox { style = { marginLeft = 0, marginRight = 0, marginBottom = 0 } };
			footer.AddToClassList("p-8");
			footer.AddToClassList("border-t");

			// Output folder
			var outputRow = new VisualElement { style = { flexDirection = FlexDirection.Row, alignItems = Align.Center } };
			outputRow.AddToClassList("mb-8");

			_output = new TextField { value = OutputFolder, style = { flexGrow = 1, marginRight = 4 } };
			_output.AddToClassList("large");
			_output.RegisterValueChangedCallback(evt => OutputFolder = evt.newValue);
			outputRow.Add(_output);

			var select = AssetLocalization.Button(SelectOutput, "assets.common.select");
			select.AddToClassList("large");
			outputRow.Add(select);

			var open = AssetLocalization.Button(OpenOutput, "assets.common.open");
			open.AddToClassList("large");
			open.style.marginLeft = 4;
			outputRow.Add(open);

			footer.Add(outputRow);

			// Platforms + Build
			var buildRow = new VisualElement { style = { flexDirection = FlexDirection.Row, alignItems = Align.Center } };

			_platforms = new PlatformPopupField { style = { flexGrow = 1 } };
			_platforms.value = _source.Platforms;
			_platforms.RegisterValueChangedCallback(evt => {
				_source.Platforms = evt.newValue;
				RefreshState();
			});
			buildRow.Add(_platforms);

			_build = AssetLocalization.Button(() => BuildAsync().Forget(), "assets.builder.build");
			_build.style.minWidth = 134;
			_build.style.marginLeft = 4;
			_build.AddToClassList("large");
			buildRow.Add(_build);

			footer.Add(buildRow);
			_root.Add(footer);

			// --- Progress / result ----------------------------------------------------------
			_buildingContainer = AssetPanelOverlay.Build(out var buildingSheet);

			var buildingTitle = AssetLocalization.Label("assets.builder.building");
			buildingTitle.AddToClassList("text-lg");
			buildingTitle.AddToClassList("text-center");
			buildingSheet.Add(AssetPanelOverlay.Heading(buildingTitle));

			_buildingStatus = AssetLocalization.Label("assets.builder.preparing");
			_buildingStatus.AddToClassList("margin-x");
			_buildingStatus.AddToClassList("my-16");

			_buildingProgress = new ProgressBar { value = 0 };
			_buildingProgress.AddToClassList("large");
			_buildingProgress.AddToClassList("margin");

			buildingSheet.Add(_buildingStatus);
			buildingSheet.Add(_buildingProgress);
			_root.Add(_buildingContainer);

			_reprint = _buildingContainer.schedule.Execute(ApplyPendingReprint).Every(REPRINT_INTERVAL_MS);
			_reprint.Pause();
			_notifications.schedule.Execute(ApplyNotifications).Every(REPRINT_INTERVAL_MS);

			_resultContainer = AssetPanelOverlay.Build(out var resultSheet);

			_resultSuccess = AssetLocalization.Label("assets.builder.built");
			_resultSuccess.style.display = DisplayStyle.None;
			_resultSuccess.AddToClassList("text-lg");
			_resultSuccess.AddToClassList("text-center");
			_resultSuccess.AddToClassList("text-success");

			_resultFailed = AssetLocalization.Label("assets.builder.failed");
			_resultFailed.style.display = DisplayStyle.None;
			_resultFailed.AddToClassList("text-lg");
			_resultFailed.AddToClassList("text-center");
			_resultFailed.AddToClassList("text-danger");

			var resultHeading = AssetPanelOverlay.Heading(_resultSuccess);
			resultHeading.Add(_resultFailed);
			resultSheet.Add(resultHeading);

			_resultDetails = new Label { style = { whiteSpace = WhiteSpace.Normal } };
			_resultDetails.AddToClassList("margin-x");
			_resultDetails.AddToClassList("my-16");
			resultSheet.Add(_resultDetails);

			var dismiss = AssetLocalization.Button(() => _resultContainer.style.display = DisplayStyle.None, "assets.common.ok");
			dismiss.AddToClassList("large");
			resultSheet.Add(dismiss);

			_root.Add(_resultContainer);

			OnNotificationsChanged(AssetNotificationHelper.Notifications.ToArray());
			ApplyNotifications();
			RefreshState();

			LanguageManager.OnLanguageChanged.AddListener(OnLanguageChanged);

			return _root;
		}

		// --- State -------------------------------------------------------------------------

		private string OutputFolder {
			get => AssetPublishSettings.Get(_source.Panel, "output_folder", _source.DefaultOutputFolder);
			set => AssetPublishSettings.Set(_source.Panel, "output_folder", value);
		}

		private void RefreshState() {
			var selection = _source.Selection;

			if (_noSelection != null)
				_noSelection.style.display = selection == null ? DisplayStyle.Flex : DisplayStyle.None;

			// Notifications describe a selected asset: with none, the empty state is all there is to say
			// (the entries are kept, so they show up as soon as an asset is picked).
			if (_notifications != null)
				_notifications.style.display = selection == null ? DisplayStyle.None : DisplayStyle.Flex;

			// « All good » only makes sense with a selection: otherwise the empty state is shown.
			if (_allGood != null)
				_allGood.style.display = selection != null && _notificationCount == 0
					? DisplayStyle.Flex
					: DisplayStyle.None;

			_platforms?.SetValueWithoutNotify(_source.Platforms);
			_platforms?.SetEnabled(selection != null);
			_selection?.SetValueWithoutNotify(selection);

			if (_build != null)
				_build.SetEnabled(!_building && selection != null && AssetNotificationHelper.Allowed);
		}

		/// <summary>
		/// Keeps the last list received. A scan raises one notification per element: rebuilding the whole
		/// list on each of them is O(n²) and slows the scan down, so the rebuild waits for
		/// <see cref="ApplyNotifications"/> (throttled by the element scheduler).
		/// </summary>
		private void OnNotificationsChanged(AssetNotification[] notifications) {
			_pendingNotifications = notifications;
			_needNotifications    = true;
		}

		private void ApplyNotifications() {
			if (!_needNotifications || _notifications == null)
				return;

			_needNotifications = false;

			var notifications = _pendingNotifications;

			_notifications.Clear();

			foreach (var notification in AssetNotificationHelper.Sorted(_source.Panel, notifications)) {
				if (notification?.Content is not { Length: > 0 })
					continue;

				// One element per message: it builds its own icon, message and buttons, and grows with
				// the text (see Nox.CCK.Editor.NotificationElement).
				var element = new LocalizedNotificationElement {
					Kind = notification.Type.ToNotificationKind(),
					LangKey = notification.Content[0],
					LangArgs = notification.Content[1..]
				};
				element.AddToClassList("mb-8");

				foreach (var action in notification.Actions)
					element.AddAction(action.Content[0], () => action.Action.Invoke(), action.Content[1..]);

				_notifications.Add(element);
			}

			_notificationCount = _notifications.childCount;
			RefreshState();
		}

		// --- Actions -----------------------------------------------------------------------

		private void SelectOutput() {
			var path = EditorUtility.OpenFolderPanel("Select output folder", string.Empty, string.Empty);

			if (string.IsNullOrEmpty(path))
				return;

			// Keep the path relative to the project so it survives a machine change.
			var dataPath = Application.dataPath;

			if (path.StartsWith(dataPath, StringComparison.OrdinalIgnoreCase))
				path = "Assets" + path[dataPath.Length..];

			_output.SetValueWithoutNotify(path);
			OutputFolder = path;
		}

		private void OpenOutput() {
			var folder = _output?.value;

			if (string.IsNullOrEmpty(folder))
				return;

			if (!System.IO.Directory.Exists(folder))
				System.IO.Directory.CreateDirectory(folder);

			Application.OpenURL(folder);
		}

		private async UniTask BuildAsync() {
			if (_building)
				return;

			var error = _source.Prepare?.Invoke();

			if (!string.IsNullOrEmpty(error)) {
				ShowResult(false, error);
				return;
			}

			_building = true;
			_build.SetEnabled(false);
			_resultContainer.style.display = DisplayStyle.None;
			_buildingContainer.style.display = DisplayStyle.Flex;
			_buildingProgress.value = 0;
			_buildingStatus.text = "Building...";
			_reprint?.Resume();

			try {
				var context = new AssetBuildContext(
					_output?.value ?? _source.DefaultOutputFolder,
					_source.Platforms,
					EngineExtensions.CurrentEngine,
					_source.Selection,
					(progress, message) => {
						_pendingProgress = Mathf.Clamp01(progress) * 100f;
						_pendingStatus   = message;
						_needReprint     = true;
					}
				);

				var result = await _source.Build(context);

				_buildingContainer.style.display = DisplayStyle.None;

				if (result == null || !result.Success) {
					var message = result?.Message
						?? "The build returned no result.";

					Logger.LogError($"Build failed: {message}", tag: LogTag);
					ShowResult(false, message);
					return;
				}

				ShowResult(true, string.Join("\n", result.Outputs.Select(output => $"{output.Key.GetPlatformName()}: {output.Value}")));
			} catch (Exception ex) {
				_buildingContainer.style.display = DisplayStyle.None;
				Logger.LogError(new Exception("Build failed", ex), tag: LogTag);
				ShowResult(false, ex.Message);
			} finally {
				_building = false;
				_reprint?.Pause();
				ApplyPendingReprint();
				_source.OnBuildFinished?.Invoke();
				RefreshState();
			}
		}

		/// <summary>
		/// Pushes the last progress text/ratio received to the UI, at most once per
		/// <see cref="REPRINT_INTERVAL_MS"/>. The build reports a message per scanned element; updating the
		/// labels on each one costs a layout per message and slows the build down.
		/// </summary>
		private void ApplyPendingReprint() {
			if (!_needReprint)
				return;

			_needReprint = false;

			if (_buildingProgress != null)
				_buildingProgress.value = _pendingProgress;

			if (_buildingStatus != null && _pendingStatus != null)
				_buildingStatus.text = _pendingStatus;
		}

		private void ShowResult(bool success, string details) {
			_buildingContainer.style.display = DisplayStyle.None;
			_resultContainer.style.display = DisplayStyle.Flex;
			_resultSuccess.style.display = success ? DisplayStyle.Flex : DisplayStyle.None;
			_resultFailed.style.display = success ? DisplayStyle.None : DisplayStyle.Flex;
			_resultDetails.text = details;
		}
	}
}
