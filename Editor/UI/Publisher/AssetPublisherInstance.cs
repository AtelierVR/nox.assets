using System;
using System.Linq;
using Cysharp.Threading.Tasks;
using Nox.CCK.Convertors;
using Nox.CCK.Language;
using Nox.CCK.Mods.Events;
using Nox.CCK.Utils;
using Nox.Editor.Panel;
using Nox.Network.Assets;
using Nox.Users;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;
using Logger = Nox.CCK.Utils.Logger;
using IPanel = Nox.Editor.Panel.IPanel;

namespace Nox.Assets.Editor {
	/// <summary>
	/// The publisher panel, generic for every asset type: it is built from an
	/// <see cref="AssetPublisherSource"/> (what a mod declares) and drives the shared pipeline
	/// (attach, update, images, version policy, publish).
	/// <para>
	/// A mod therefore only registers a panel and a source: no UI code of its own.
	/// </para>
	/// </summary>
	public class AssetPublisherInstance : IInstance {
		private const string LogTag = "AssetsPublisherUI";

		private readonly IPanel _panel;
		private readonly IWindow _window;
		private readonly AssetPublisherSource _source;

		private VisualElement _root;
		private VisualElement _body;
		private VisualElement _notLogged;
		private VisualElement _noSelection;
		private VisualElement _attachSection;
		private VisualElement _attachedSection;
		private AssetPublishFoldout _notificationsFoldout;
		private VisualElement _notifications;

		private ObjectField _selection;
		private TextField _attachId;
		private TextField _attachServer;
		private TextField _infoName;
		private TextField _infoDescription;
		private TextField _infoServer;
		private TextField _infoId;
		private ReleaseSelectionField _releaseField;
		private TextField _releaseName;
		private TextField _releaseId;
		private TextField _releaseNote;
		private TextField _releaseTitle;
		private ChoicePopupField<AssetChannel> _releaseChannel;
		private LocalizedButton _saveNote;

		/// <summary>Note shown instead of « Save » while the release does not exist yet (it is created by the publish).</summary>
		private LocalizedNotificationElement _releaseHint;

		/// <summary>Whether the release the form describes exists on the node — the publish creates it otherwise.</summary>
		private bool _releaseExists;
		private PlatformPopupField _platforms;
		private Button _publish;
		private AssetImageGrid _images;

		private VisualElement _progressContainer;
		private ProgressBar _progress;
		private Label _status;
		private VisualElement _resultContainer;
		private Label _resultSuccess;
		private Label _resultFailed;
		private Label _result;

		private bool _publishing;

		private const int REPRINT_INTERVAL_MS = 33;
		private float _pendingProgress;
		private string _pendingStatus;
		private bool _needReprint;
		private IVisualElementScheduledItem _reprint;

		private AssetNotification[] _pendingNotifications;
		private bool _needNotifications;

		/// <summary>Selection the auto-attach was already attempted for (avoid retry loops).</summary>
		private UnityEngine.Object _autoAttachTried;

		/// <summary>Release picked in the dropdown, kept so the publish targets it even when the descriptor
		/// could not be written (prefab stage, working copy...).</summary>
		private IAssetRelease _selectedRelease;

		/// <summary><c>server:id</c> of the asset the grid was last loaded for.</summary>
		private string _imagesBoundFor;

		/// <summary>« asset@version » the release check already ran for.</summary>
		private string _releaseCheckedFor;

		/// <summary>Guards <see cref="RefreshSelection"/> against re-entrance (it calls RefreshAttached).</summary>
		private bool _refreshing;

		/// <summary>Subscription to the <c>user_updated</c> event, so the form follows login state.</summary>
		private EventSubscription _userSubscription;

		/// <summary>Guards the one-shot current-user fetch.</summary>
		private bool _fetchingUser;

		/// <summary>Identifier of the user the form was last refreshed for (<c>""</c> = nobody).</summary>
		private string _lastUser;

		/// <summary>Next allowed attempt of <see cref="EnsureUserAsync"/>.</summary>
		private double _nextUserFetch;

		public AssetPublisherInstance(IPanel panel, IWindow window, AssetPublisherSource source) {
			_panel = panel;
			_window = window;
			_source = source ?? throw new ArgumentNullException(nameof(source));

			_source.AttachedChanged.AddListener(OnAttachedChanged);
			_source.SelectionChanged.AddListener(OnSelectionChanged);
		}

		// ---------------------------------------------------------------------------------------
		// IInstance
		// ---------------------------------------------------------------------------------------

		public IPanel GetPanel()
			=> _panel;

		public IWindow GetWindow()
			=> _window;

		public string GetTitle()
			=> _source.Title;

		public IToolOption[] GetOptions()
			=> _source.Options(_window);

		public void OnDestroy() {
			EditorApplication.update -= OnEditorUpdate;
			_source.AttachedChanged.RemoveListener(OnAttachedChanged);
			_source.SelectionChanged.RemoveListener(OnSelectionChanged);
			LanguageManager.OnLanguageChanged.RemoveListener(OnLanguageChanged);
			AssetNotificationHelper.OnNotificationsChanged.RemoveListener(OnNotificationsChanged);
			EditorApplication.projectChanged -= OnProjectChanged;

			if (_userSubscription != null) {
				Editor.CoreAPI?.EventAPI.Unsubscribe(_userSubscription);
				_userSubscription = null;
			}

			AssetPublisherNotifications.Clear(_source);

			if (_panel is AssetPublisherPanel provider)
				provider.Instance = null;
		}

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
			_selection.RegisterValueChangedCallback(evt => OnSelectionChanged(evt.newValue));

			header.Add(_selection);
			AssetSelectionField.Attach(
				_selection,
				() => _source.Candidates(),
				null,
				candidate => _source.Describe(candidate)
			);

			_root.Add(header);

			// --- Scrollable body -----------------------------------------------------------
			var scroll = new ScrollView { style = { flexGrow = 1 } };
			// Lets the content fill the viewport, so the state boxes can be centred vertically.
			scroll.AddToClassList("scroll-full");

			_body = new VisualElement { style = { flexGrow = 1 } };
			scroll.Add(_body);
			_root.Add(scroll);

			_notLogged = BuildStateBox("assets.publisher.not_logged.title", "assets.publisher.not_logged.detail");
			_noSelection = BuildStateBox(
				"assets.publisher.no_selection.title",
				"assets.publisher.no_selection.detail",
				_source.Label
			);
			_attachSection = BuildAttachSection();
			_attachedSection = BuildAttachedSection();

			_body.Add(_notLogged);
			_body.Add(_noSelection);
			_body.Add(_attachSection);
			_body.Add(_attachedSection);

			// --- Footer --------------------------------------------------------------------
			var footer = new GroupBox { style = { flexDirection = FlexDirection.Row, marginLeft = 0, marginRight = 0, marginBottom = 0 } };
			footer.AddToClassList("p-8");
			footer.AddToClassList("border-t");

			_platforms = new PlatformPopupField { style = { flexGrow = 1 } };
			_platforms.RegisterValueChangedCallback(evt => _source.Platforms = evt.newValue);
			footer.Add(_platforms);

			_publish = AssetLocalization.Button(() => PublishAsync().Forget(), "assets.publisher.publish");
			_publish.style.minWidth = 134;
			_publish.AddToClassList("large");
			footer.Add(_publish);

			_root.Add(footer);

			// --- Progress / result ---------------------------------------------------------
			// Drawn over the panel, like the old publisher UXML: a modal layer covering the page with
			// a sheet pinned at its bottom (title, status, progress bar), then the same sheet for the
			// outcome of the publish.
			_progressContainer = AssetPanelOverlay.Build(out var progressSheet);

			var progressTitle = AssetLocalization.Label("assets.publisher.publish");
			progressTitle.AddToClassList("text-lg");
			progressTitle.AddToClassList("text-center");
			progressSheet.Add(AssetPanelOverlay.Heading(progressTitle));

			_status = AssetLocalization.Label("assets.builder.preparing");
			_status.AddToClassList("margin-x");
			_status.AddToClassList("my-16");

			_progress = new ProgressBar { value = 0 };
			_progress.AddToClassList("large");
			_progress.AddToClassList("margin");

			progressSheet.Add(_status);
			progressSheet.Add(_progress);
			_root.Add(_progressContainer);

			_reprint = _progressContainer.schedule.Execute(ApplyPendingReprint).Every(REPRINT_INTERVAL_MS);
			_reprint.Pause();

			_resultContainer = AssetPanelOverlay.Build(out var resultSheet);

			// The heading carries the keyword of the outcome, coloured; the message under it keeps the
			// normal text colour, so it stays readable whatever the result.
			var resultHeading = new VisualElement();
			resultHeading.AddToClassList("border-b");
			resultHeading.AddToClassList("mb-8");
			resultHeading.AddToClassList("pb-8");

			_resultSuccess = AssetLocalization.Label("assets.publisher.published");
			_resultSuccess.style.display = DisplayStyle.None;
			_resultSuccess.AddToClassList("text-lg");
			_resultSuccess.AddToClassList("text-center");
			_resultSuccess.AddToClassList("text-success");

			_resultFailed = AssetLocalization.Label("assets.publisher.failed");
			_resultFailed.style.display = DisplayStyle.None;
			_resultFailed.AddToClassList("text-lg");
			_resultFailed.AddToClassList("text-center");
			_resultFailed.AddToClassList("text-danger");

			resultHeading.Add(_resultSuccess);
			resultHeading.Add(_resultFailed);
			resultSheet.Add(resultHeading);

			_result = new Label { style = { whiteSpace = WhiteSpace.Normal } };
			_result.AddToClassList("margin-x");
			_result.AddToClassList("my-16");
			resultSheet.Add(_result);

			var dismiss = AssetLocalization.Button(
				() => _resultContainer.style.display = DisplayStyle.None,
				"assets.common.ok"
			);
			dismiss.AddToClassList("large");
			resultSheet.Add(dismiss);

			_root.Add(_resultContainer);

			// --- Initial state -------------------------------------------------------------
			// The user can log in (or out) while the panel is open: follow the event bus;
			// the update loop below only retries the initial fetch.
			_userSubscription = Editor.CoreAPI?.EventAPI.Subscribe("user_update", _ => OnUserUpdated());
			_lastUser = CurrentUser?.Identifier.ToString() ?? string.Empty;
			EditorApplication.update += OnEditorUpdate;
			LanguageManager.OnLanguageChanged.AddListener(OnLanguageChanged);

			AssetNotificationHelper.OnNotificationsChanged.AddListener(OnNotificationsChanged);
			EditorApplication.projectChanged += OnProjectChanged;
			OnNotificationsChanged(AssetNotificationHelper.Notifications.ToArray());
			ApplyNotifications();

			RefreshLogin();
			RefreshSelection();

			// Current is only filled after a fetch: ask the node so the panel does not claim
			// « Not Logged In » while a session is already open. It then attaches the asset of the
			// selection, which is what loads the images and the release — no request issued here, so
			// nothing can start before the asset itself is known.
			EnsureUserAsync().Forget();

			return _root;
		}

		// ---------------------------------------------------------------------------------------
		// Notifications
		// ---------------------------------------------------------------------------------------

		/// <summary>
		/// A language pack may have been reimported (a value changed in a <c>lang.asset</c>): the labels of the
		/// form resolved their text when they were built, so they are refreshed here before the notifications
		/// — built from the same keys — are rebuilt.
		/// </summary>
		private void OnProjectChanged() {
			AssetLocalization.Refresh(_root);
			OnNotificationsChanged(AssetNotificationHelper.Notifications.ToArray());
			ApplyNotifications();
		}

		/// <summary>
		/// Keeps the last list received. A scan or a verification raises one notification per element:
		/// rebuilding the whole list on each of them is O(n²) and slows the operation down, so the rebuild
		/// waits for <see cref="ApplyNotifications"/> (throttled by the element scheduler).
		/// </summary>
		private void OnNotificationsChanged(AssetNotification[] notifications) {
			_pendingNotifications = notifications;
			_needNotifications    = true;
		}

		private void ApplyNotifications() {
			if (!_needNotifications || _notifications == null)
				return;

			_needNotifications = false;

			_notifications.Clear();

			foreach (var notification in AssetNotificationHelper.Sorted(_source.Panel, _pendingNotifications)) {
				if (notification?.Content is not { Length: > 0 })
					continue;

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

			// The empty state is a placeholder, not a notification: it is not counted in the title.
			var count = _notifications.childCount;

			if (count == 0)
				_notifications.Add(AssetLocalization.Label("assets.publisher.notifications.empty"));

			_notificationsFoldout.LangArgs = new object[] { count };
		}

		// ---------------------------------------------------------------------------------------
		// Construction helpers (styled with the shared nox.style.uss classes)
		// ---------------------------------------------------------------------------------------

		private static VisualElement BuildStateBox(string titleKey, string detailKey, params object[] args) {
			var box = new GroupBox { style = { flexGrow = 1, justifyContent = Justify.Center, display = DisplayStyle.None } };
			box.AddToClassList("p-8");
			box.AddToClassList("m-0");

			var titleLabel = AssetLocalization.Label(titleKey, args);
			titleLabel.AddToClassList("text-lg");
			titleLabel.AddToClassList("text-center");
			titleLabel.AddToClassList("mb-8");

			var detailLabel = AssetLocalization.Label(detailKey, args);
			detailLabel.AddToClassList("text-center");

			box.Add(titleLabel);
			box.Add(detailLabel);
			return box;
		}

		private VisualElement BuildAttachSection() {
			var box = new GroupBox { style = { display = DisplayStyle.None } };
			box.AddToClassList("p-8");
			box.AddToClassList("m-0");
			box.AddToClassList("border-b");

			var title = AssetLocalization.Label("assets.publisher.attach", _source.Label);
			title.AddToClassList("text-lg");
			title.AddToClassList("mb-8");
			box.Add(title);

			_attachId = AddRow(box, "assets.publisher.id", new TextField { }, AssetLocalization.Text("assets.publisher.id.placeholder")) as TextField;
			_attachServer = AddRow(box, "assets.publisher.server", new TextField { }, AssetLocalization.Text("assets.publisher.server.placeholder")) as TextField;

			if (_attachServer != null)
				_attachServer.SetEnabled(false);

			var attach = AssetLocalization.Button(() => AttachAsync().Forget(), "assets.publisher.attach", _source.Label);
			attach.AddToClassList("large");
			attach.AddToClassList("mt-8");
			box.Add(attach);

			return box;
		}

		private VisualElement BuildAttachedSection() {
			// The current selection is a section of its own: the header above it already draws the top
			// rule, so only the bottom one is needed here. The last foldout drops its own rule so it is
			// not doubled.
			var container = new VisualElement { style = { display = DisplayStyle.None } };
			container.AddToClassList("border-b");

			// --- Information -----------------------------------------------------------------
			var info = new VisualElement();

			_infoServer = AddReadOnlyRow(info, "assets.publisher.server");
			_infoId = AddReadOnlyRow(info, "assets.publisher.id");

			_infoName = AddRow(info, "assets.publisher.name", new TextField { }, null) as TextField;
			_infoDescription = AddRow(info, "assets.publisher.description", new TextField { multiline = true }, null) as TextField;

			// Values the mod contributes (capacity, viseme count...): typed rows, above the buttons.
			foreach (var entry in _source.Info)
				if (entry != null)
					info.Add(entry.Build());

			var refresh = AssetLocalization.Button(() => _source.RefreshAsync().Forget(), "assets.common.refresh");
			var detach = AssetLocalization.Button(() => { _source.Detach(); RefreshSelection(); }, "assets.publisher.detach");
			var update = AssetLocalization.Button(() => UpdateInfoAsync().Forget(), "assets.publisher.update");

			var actions = new VisualElement { style = { flexDirection = FlexDirection.Row } };
			actions.AddToClassList("mt-8");
			foreach (var button in new[] { refresh, detach, update }) {
				button.AddToClassList("large");
				button.style.flexGrow = 1;
				button.style.marginRight = 4;
				actions.Add(button);
			}
			info.Add(actions);

			container.Add(Foldout("information", "assets.publisher.information", info, true, _source.Label));

			// --- Release ---------------------------------------------------------------------
			var release = new VisualElement();

			var versionRow = new VisualElement { style = { flexDirection = FlexDirection.Row, alignItems = Align.Center } };
			versionRow.AddToClassList("mb-8");
			var versionLabel = AssetLocalization.Label("assets.publisher.version");
			versionLabel.style.minWidth = 100;
			versionRow.Add(versionLabel);

			// The releases the asset already carries, and « create » for the next one: the list is read when
			// the popup opens, so a version published elsewhere shows up without refreshing the panel.
			_releaseField = new ReleaseSelectionField {
				style = { flexGrow = 1 },
				Releases = query => _source.FetchReleasesAsync(query),
				Describe = DescribeRelease
			};
			_releaseField.ReleaseSelected.AddListener(ApplyRelease);
			_releaseField.CreateRequested.AddListener(() => CreateReleaseAsync().Forget());
			versionRow.Add(_releaseField);
			release.Add(versionRow);

			// Identifier of the release on the node. Only a new release can be given one — the node assigns the
			// next free number when it stays empty — so the field is read-only once the release exists.
			_releaseId = AddRow(
				release,
				"assets.publisher.release.id",
				new TextField(),
				_source.Release.ToString()
			) as TextField;
			_releaseId.RegisterValueChangedCallback(evt => _source.ReleaseId = evt.newValue);
			RefreshReleaseId(null);

			// Name (slug) of the release: the route key its files are addressed with. Empty keeps the version,
			// which is what the release is called by default — so a new release starts with nothing in it.
			_releaseName = AddRow(
				release,
				"assets.publisher.release.name",
				new TextField { value = _source.ReleaseName ?? string.Empty },
				null
			) as TextField;
			_releaseName.RegisterValueChangedCallback(evt => {
				// Only stored: the dropdown keeps showing the release as the node knows it until « Save » — a
				// character typed here is not a name yet, and the existence check is not run per keystroke.
				_source.ReleaseName = evt.newValue;
			});

			// Title and channel of the release: the other writable fields of the release route
			// (its name is the version, the route key the files are addressed with).
			_releaseTitle = AddRow(
				release,
				"assets.publisher.release.title",
				new TextField { value = _source.ReleaseTitle ?? string.Empty },
				null
			) as TextField;
			_releaseTitle.RegisterValueChangedCallback(evt => _source.ReleaseTitle = evt.newValue);

			_releaseChannel = BuildChannelRow(release, "assets.publisher.release.channel");

			// Changelog of the release, laid out like the Description field of the information block:
			// it is stored on the release when it is created (publish), or patched by « Save ».
			_releaseNote = AddRow(release, "assets.publisher.changelog", new TextField { multiline = true, value = _source.ReleaseNote }, null) as TextField;
			_releaseNote.style.minHeight = 80;
			_releaseNote.RegisterValueChangedCallback(evt => _source.ReleaseNote = evt.newValue);

			// The release does not exist yet when the form opens: the note above « Save » says it is the
			// publish that creates it, with the name, id, title and note typed here.
			_releaseHint = new LocalizedNotificationElement {
				Kind = NotificationKind.Info,
				LangKey = "assets.publisher.release.pending",
				LangArgs = new object[] { _source.CurrentReleaseName }
			};
			_releaseHint.AddToClassList("mb-8");
			release.Add(_releaseHint);

			var noteActions = new VisualElement { style = { flexDirection = FlexDirection.Row } };
			noteActions.AddToClassList("mt-8");

			// « Save » patches the release the form describes: it only makes sense once the publish created it.
			_saveNote = AssetLocalization.Button(() => SaveReleaseAsync().Forget(), "assets.common.save");
			_saveNote.AddToClassList("large");
			_saveNote.style.flexGrow = 1;
			_saveNote.SetEnabled(false);
			noteActions.Add(_saveNote);
			release.Add(noteActions);

			RefreshSaveNoteState();

			container.Add(Foldout("release", "assets.publisher.release", release));

			// --- Images ----------------------------------------------------------------------
			_images = new AssetImageGrid();
			container.Add(Foldout("images", "assets.publisher.images", _images));

			// --- Notifications ---------------------------------------------------------------
			// Messages every asset kind pushes into the shared list (see AssetNotificationHelper), the same
			// ones the builder panel shows. They describe the attached asset, so the section lives with the
			// others: it is hidden with them, styled and remembered like them (see Foldout).
			_notifications = new VisualElement { name = "notifications" };
			_notificationsFoldout = Foldout("notifications", "assets.publisher.notifications", _notifications, true, 0);
			container.Add(_notificationsFoldout);
			_notifications.schedule.Execute(ApplyNotifications).Every(REPRINT_INTERVAL_MS);

			// --- Advanced --------------------------------------------------------------------
			// Version policies of the release: opt-in, so a release is published under the version and the
			// name typed in the release section.
			var advanced = new VisualElement();
			AddToggleRow(advanced, "assets.publisher.auto_version", "auto_version");
			AddToggleRow(advanced, "assets.publisher.strict_version", "strict_version");
			container.Add(Foldout("advanced", "assets.publisher.advanced", advanced, false));

			// --- Sections contributed by the mod ---------------------------------------------
			foreach (var section in _source.Sections) {
				var content = new VisualElement();
				section.Build(content, _source);
				container.Add(Foldout(section.Id, section.TitleKey, content, section.DefaultExpanded));
			}

			// The last section must not draw its own bottom rule: the container already has one.
			container.Children().LastOrDefault()?.AddToClassList("border-none");

			return container;
		}

		private AssetPublishFoldout Foldout(
			string id,
			string langKey,
			VisualElement content,
			bool defaultExpanded = true,
			params object[] args
		) {
			var foldout = new AssetPublishFoldout(_source.Panel, id, langKey, defaultExpanded, args);

			foldout.Add(content);
			return foldout;
		}

		private static VisualElement AddRow(VisualElement parent, string labelKey, VisualElement field, string placeholder) {
			var row = new VisualElement { style = { flexDirection = FlexDirection.Row, alignItems = Align.Center, marginBottom = 8 } };
			var label = AssetLocalization.Label(labelKey);
			label.style.minWidth = 100;
			row.Add(label);

			if (field is TextField text && placeholder != null)
				text.textEdition.placeholder = placeholder;

			field.AddToClassList("large");
			field.style.flexGrow = 1;

			row.Add(field);
			parent.Add(row);
			return field;
		}

		/// <summary>
		/// Row of a value the user cannot change (server, id...): a read-only field, so it lines up with the
		/// editable rows instead of looking like a label.
		/// </summary>
		private static TextField AddReadOnlyRow(VisualElement parent, string labelKey) {
			var field = new TextField { isReadOnly = true };

			// Shared class of the panels (nox.style.uss): it carries the look of a value the user cannot edit.
			field.AddToClassList("readonly");
			field.AddToClassList("large");

			return AddRow(parent, labelKey, field, null) as TextField;
		}

		private void AddToggleRow(VisualElement parent, string labelKey, string key) {
			var row = new VisualElement { style = { flexDirection = FlexDirection.Row, alignItems = Align.Center, marginBottom = 8 } };
			var label = AssetLocalization.Label(labelKey);
			label.style.minWidth = 150;
			row.Add(label);

			var toggle = new Toggle { value = AssetPublishSettings.Get(_source.Panel, key, false) };
			toggle.AddToClassList("large");
			toggle.style.flexGrow = 1;
			toggle.RegisterValueChangedCallback(evt => AssetPublishSettings.Set(_source.Panel, key, evt.newValue));

			row.Add(toggle);
			parent.Add(row);
		}

		/// <summary>Channels offered by the release section, in the order of the popup.</summary>
		private static readonly AssetChannel[] Channels = {
			AssetChannel.Stable,
			AssetChannel.Candidate,
			AssetChannel.Nightly
		};

		/// <summary>Localized name of a channel.</summary>
		private static string ChannelName(AssetChannel channel)
			=> AssetLocalization.Text(channel switch {
				AssetChannel.Candidate => "assets.publisher.channel.candidate",
				AssetChannel.Nightly => "assets.publisher.channel.nightly",
				_ => "assets.publisher.channel.stable"
			});

		/// <summary>Channel shown in the form: an unknown channel is published as stable.</summary>
		private static AssetChannel NormalizeChannel(AssetChannel channel)
			=> Array.IndexOf(Channels, channel) < 0 ? AssetChannel.Stable : channel;

		/// <summary>Row selecting the channel of the release.</summary>
		private ChoicePopupField<AssetChannel> BuildChannelRow(VisualElement parent, string labelKey) {
			var row = new VisualElement { style = { flexDirection = FlexDirection.Row, alignItems = Align.Center, marginBottom = 8 } };
			var label = AssetLocalization.Label(labelKey);
			label.style.minWidth = 100;
			row.Add(label);

			var field = new ChoicePopupField<AssetChannel>(ChannelName) { style = { flexGrow = 1 } };
			field.SetChoices(Channels);
			field.SetSelectionWithoutNotify(new[] { NormalizeChannel(_source.ReleaseChannel) });
			field.SelectionChanged.AddListener(_ => _source.ReleaseChannel = field.Value);

			row.Add(field);
			parent.Add(row);
			return field;
		}

		/// <summary>Shows the channel stored for the panel in the popup.</summary>
		private void RefreshReleaseChannel() {
			if (_releaseChannel == null)
				return;

			// Setting the selection re-reads the label, so a language change is picked up here too.
			_releaseChannel.SetChoices(Channels);
			_releaseChannel.SetSelectionWithoutNotify(new[] { NormalizeChannel(_source.ReleaseChannel) });
		}

		// ---------------------------------------------------------------------------------------
		// State
		// ---------------------------------------------------------------------------------------

		private static IUserAPI UserAPI
			=> Editor.CoreAPI?.ModAPI.GetMod("users")?.GetInstance<IUserAPI>();

		/// <summary>Current user, or <c>null</c> when nobody is logged in.</summary>
		private static ICurrentUser CurrentUser {
			get {
				try {
					return UserAPI?.Current;
				} catch {
					return null;
				}
			}
		}

		/// <summary>A user counts as logged in once the node has given it a server.</summary>
		private static bool LoggedIn {
			get {
				var user = CurrentUser;
				return user != null && !string.IsNullOrEmpty(user.Server);
			}
		}

		/// <summary>
		/// Reads the current user from the node the first time the panel needs it: <c>Current</c> is
		/// only filled after a <c>FetchCurrent</c>, so without this the panel says « Not Logged In » even
		/// though a session is open.
		/// </summary>
		private async UniTask EnsureUserAsync() {
			if (CurrentUser != null || _fetchingUser)
				return;

			var userApi = UserAPI;

			if (userApi == null)
				return;

			_fetchingUser = true;

			try {
				await userApi.FetchCurrent();
			} catch (Exception exception) {
				Logger.LogDebug($"Could not read the current user: {exception.Message}", tag: LogTag);
			} finally {
				_fetchingUser = false;
			}

			RefreshLogin();
			RefreshSelection();
		}

		private void OnLanguageChanged(string language)
			=> AssetLocalization.Refresh(_root);

		private void OnUserUpdated() {
			// A new user means a new server: the previously attached asset and the auto-attach attempt
			// (which depends on the user) are stale.
			_source.ResetAttached();
			_imagesBoundFor = null;
			_autoAttachTried = null;

			RefreshLogin();
			RefreshSelection();
		}

		private void RefreshLogin() {
			var user = CurrentUser;
			var loggedIn = LoggedIn;

			_notLogged.style.display = loggedIn ? DisplayStyle.None : DisplayStyle.Flex;

			if (loggedIn && _attachServer != null)
				_attachServer.SetValueWithoutNotify(user.Server);

			if (!loggedIn) {
				_noSelection.style.display = DisplayStyle.None;
				_attachSection.style.display = DisplayStyle.None;
				_attachedSection.style.display = DisplayStyle.None;
			}

		}

		/// <summary>
		/// Watches the current user from the editor loop: the users mod fills <c>Current</c> asynchronously
		/// (and <c>user_updated</c> may fire before the panel subscribes), so the form assumes nothing and
		/// simply reacts when the identifier changes.
		/// </summary>
		private void OnEditorUpdate() {
			var user = CurrentUser;
			var identifier = user?.Identifier.ToString() ?? string.Empty;

			if (identifier != _lastUser) {
				_lastUser = identifier;
				OnUserUpdated();
				return;
			}

			// Nobody known yet: retry the fetch, at most every 5 seconds.
			if (user == null && !_fetchingUser && EditorApplication.timeSinceStartup >= _nextUserFetch) {
				_nextUserFetch = EditorApplication.timeSinceStartup + 5d;
				EnsureUserAsync().Forget();
			}
		}

		private void OnSelectionChanged(UnityEngine.Object selection) {
			_source.Selection = selection;
			_source.ResetAttached();
			_autoAttachTried = null;

			RefreshSelection();
		}

		private void OnAttachedChanged(IAsset asset) {
			_selectedRelease = null;
			RefreshSelection();
		}

		private void RefreshSelection() {
			if (_refreshing)
				return;

			_refreshing = true;

			bool autoAttach;

			try {
				autoAttach = RefreshSelectionInternal();
			} finally {
				_refreshing = false;
			}

			// Started outside the guard: the attach completes synchronously often enough, and its
			// AttachedChanged handler must be able to refresh the form.
			if (autoAttach)
				AutoAttachAsync().Forget();
		}

		private bool RefreshSelectionInternal() {
			var selection = _source.Selection;
			var attached = _source.Attached;

			_selection.SetValueWithoutNotify(selection);

			var loggedIn = LoggedIn;

			// Only one state box at a time: not logged in > nothing selected > attach form > attached.
			_notLogged.style.display = loggedIn ? DisplayStyle.None : DisplayStyle.Flex;

			// Same states as shared notifications, so the other panels show what this one shows.
			AssetPublisherNotifications.Update(_source, loggedIn);

			_noSelection.style.display = !loggedIn || selection != null
				? DisplayStyle.None
				: DisplayStyle.Flex;

			var hasSelection = selection != null;

			_attachSection.style.display = loggedIn && hasSelection && attached == null ? DisplayStyle.Flex : DisplayStyle.None;
			_attachedSection.style.display = loggedIn && hasSelection && attached != null ? DisplayStyle.Flex : DisplayStyle.None;

			_platforms?.SetValueWithoutNotify(_source.Platforms);
			_platforms?.SetEnabled(selection != null);
			_publish?.SetEnabled(attached != null && AssetNotificationHelper.Allowed);

			// A published descriptor already carries its asset id: attach it without asking.
			var autoAttach = loggedIn && selection != null && attached == null && !ReferenceEquals(_autoAttachTried, selection);

			if (autoAttach)
				_autoAttachTried = selection;

			if (attached != null)
				RefreshAttached();

			return autoAttach;
		}

		private async UniTask AutoAttachAsync() {
			var attached = await _source.TryAutoAttachAsync();

			// SetAttached already raised AttachedChanged (→ RefreshSelection); only refresh when nothing
			// was attached, so the attach form/state stays correct.
			if (!attached)
				RefreshSelection();
		}

		private void RefreshAttached() {
			var attached = _source.Attached;

			_infoServer.SetValueWithoutNotify(attached?.Server ?? "-");
			_infoId.SetValueWithoutNotify(attached?.Id.ToString() ?? "-");
			_infoName.SetValueWithoutNotify(_source.AttachedTitle ?? string.Empty);
			_infoDescription.SetValueWithoutNotify(_source.AttachedDescription ?? string.Empty);

			if (_releaseField != null)
				RefreshReleaseLabel(null);

			_releaseName?.SetValueWithoutNotify(_source.ReleaseName ?? string.Empty);
			_releaseNote?.SetValueWithoutNotify(_source.ReleaseNote ?? string.Empty);
			_releaseTitle?.SetValueWithoutNotify(_source.ReleaseTitle ?? string.Empty);

			RefreshReleaseChannel();

			var key = attached == null ? null : $"{attached.Server}:{attached.Id}";

			if (attached != null && _images != null && key != _imagesBoundFor) {
				_imagesBoundFor = key;
				_images.Bind(attached.Server, _source.Endpoint, attached.Id.ToString());
				_images.ShowAsync(attached).Forget();
			}

			RefreshSaveNoteAsync().Forget();
		}

		// ---------------------------------------------------------------------------------------
		// Actions
		// ---------------------------------------------------------------------------------------

		private async UniTask AttachAsync() {
			if (uint.TryParse(_attachId?.value ?? string.Empty, out var id) == false)
				id = 0;

			var asset = await _source.AttachAsync(id);

			if (asset == null)
				Logger.OpenDialog(
					AssetLocalization.Text("assets.common.error"),
					AssetLocalization.Text("assets.publisher.attach_failed", _source.Label.ToLowerInvariant()),
					AssetLocalization.Text("assets.common.ok")
				);

			RefreshSelection();
		}

		private async UniTask UpdateInfoAsync() {
			var updated = await _source.UpdateAsync(_infoName?.value ?? string.Empty, _infoDescription?.value ?? string.Empty);

			if (!updated)
				Logger.OpenDialog(
					AssetLocalization.Text("assets.common.error"),
					AssetLocalization.Text("assets.publisher.release.failed"),
					AssetLocalization.Text("assets.common.ok")
				);
		}

		/// <summary>
		/// Starts a new release: the next version the node knows of, with an empty title and note — what the
		/// publish writes. « Create » replaces the old « detect » button of the numeric field.
		/// </summary>
		private async UniTask CreateReleaseAsync() {
			var latest = await AssetPublisher.DetectLatestVersion(_source.Server, _source.Endpoint, _source.AssetRef);

			_source.Release = latest + 1;
			_source.ReleaseTitle = string.Empty;
			_source.ReleaseNote = string.Empty;
			_source.ReleaseChannel = AssetChannel.Stable;

			_source.ReleaseName = string.Empty;
			_source.ReleaseId = string.Empty;
			_selectedRelease = null;

			_releaseTitle?.SetValueWithoutNotify(string.Empty);
			_releaseNote?.SetValueWithoutNotify(string.Empty);
			_releaseName?.SetValueWithoutNotify(string.Empty);
			RefreshReleaseChannel();

			_releaseCheckedFor = null;
			_releaseExists = false;
			RefreshSaveNoteState();
			RefreshReleaseLabel(false);
			RefreshReleaseId(null);
			RefreshSaveNoteAsync().Forget();
		}

		/// <summary>
		/// Applies the release picked in the dropdown: its version becomes the one to publish, and its title,
		/// note and channel are shown, ready to be patched by « Save ».
		/// </summary>
		private void ApplyRelease(IAssetRelease release) {
			if (release == null)
				return;

			_source.ReleaseName = release.Name ?? string.Empty;
			_source.Release = release.Id;
			_selectedRelease = release;
			_source.ReleaseId = string.Empty; // its id is the one the node gave it
			_releaseName?.SetValueWithoutNotify(_source.ReleaseName);

			var note = release.Changelog?.Resolve() ?? string.Empty;
			_source.ReleaseNote = note;
			_releaseNote?.SetValueWithoutNotify(note);

			var title = release.Title?.Resolve() ?? string.Empty;
			_source.ReleaseTitle = title;
			_releaseTitle?.SetValueWithoutNotify(title);

			_source.ReleaseChannel = release.Channel == AssetChannel.Unknown ? AssetChannel.Stable : release.Channel;
			RefreshReleaseChannel();

			_releaseCheckedFor = null;
			_releaseExists = true;
			RefreshSaveNoteState();
			RefreshReleaseLabel(true, release.Name);
			RefreshReleaseId(release);
			RefreshSaveNoteAsync().Forget();
		}

		/// <summary>Text of a release in the dropdown: its version, its channel and its title.</summary>
		private string DescribeRelease(IAssetRelease release) {
			if (release == null)
				return string.Empty;

			var text = release.Name;
			var channel = NormalizeChannel(release.Channel);

			if (channel != AssetChannel.Stable)
				text += $" · {ChannelName(channel)}";

			var title = release.Title?.Resolve();

			return string.IsNullOrEmpty(title) ? text : $"{text} — {title}";
		}

		/// <summary>
		/// Text of the button: the name of the release about to be published — its version, or the name the
		/// panel read — saying whether it already exists (<paramref name="existing"/> left <c>null</c> until
		/// the panel checked).
		/// </summary>
		private void RefreshReleaseLabel(bool? existing, string name = null) {
			if (_releaseField == null)
				return;

			var text = string.IsNullOrEmpty(name)
				? _source.Release.ToString()
				: name;

			_releaseField.Text = existing == false
				? AssetLocalization.Text("assets.publisher.release.new", text)
				: text;
		}

		/// <summary>
		/// Identifier of the release the form read: read-only once it exists. A new release is the only one that
		/// can be given an id — the node auto-assigns the next free number when the field stays empty, which
		/// the placeholder shows.
		/// </summary>
		private void RefreshReleaseId(IAssetRelease release) {
			if (_releaseId == null)
				return;

			var draft = release == null;

			_releaseId.isReadOnly = !draft;
			_releaseId.EnableInClassList("readonly", !draft);
			_releaseId.textEdition.placeholder = draft
				? _source.Release.ToString()
				: string.Empty;
			_releaseId.SetValueWithoutNotify(draft ? _source.ReleaseId ?? string.Empty : release.Id.ToString());
		}

		/// <summary>
		/// Applies the typed name, title, note and channel to the release of the current version. The name may
		/// have been renamed (and normalised by the node), so the form and the dropdown are refreshed from what
		/// was saved, and the existence check restarts (it is keyed on the asset and version only).
		/// <para>
		/// It never creates the release: the publish does (<c>AssetPublisher.Publish</c> calls
		/// <c>CreateRelease</c> with these very fields), so the button stays off until then.
		/// </para>
		/// </summary>
		private async UniTask SaveReleaseAsync() {
			var saved = await _source.SaveReleaseAsync(
				_releaseTitle?.value ?? _source.ReleaseTitle,
				_releaseNote?.value ?? string.Empty,
				_source.ReleaseChannel
			);

			if (saved) {
				_releaseCheckedFor = null;
				_releaseName?.SetValueWithoutNotify(_source.ReleaseName);
				RefreshReleaseLabel(true, _source.CurrentReleaseName);
			} else {
				Logger.OpenDialog(
					AssetLocalization.Text("assets.publisher.release"),
					AssetLocalization.Text("assets.publisher.release.missing", _source.Release),
					AssetLocalization.Text("assets.common.ok")
				);
			}

			RefreshSaveNoteAsync().Forget();
		}

		/// <summary>
		/// « Save » only patches the metadata of a release that exists: a new release is created by the publish,
		/// so the button stays off and a note explains it instead (see « release pending »).
		/// </summary>
		private void RefreshSaveNoteState() {
			if (_saveNote == null)
				return;

			_saveNote.SetEnabled(_releaseExists);

			if (_releaseHint == null)
				return;

			_releaseHint.LangArgs = new object[] { _source.CurrentReleaseName };
			_releaseHint.style.display = _releaseExists ? DisplayStyle.None : DisplayStyle.Flex;
		}

		/// <summary>
		/// Checks once per (asset, version) whether the release exists — « Save » becomes « Create » until it
		/// does — and refreshes what the form shows about it.
		/// </summary>
		private async UniTask RefreshSaveNoteAsync() {
			if (_saveNote == null)
				return;

			var key = $"{_source.Server}:{_source.AssetRef}:{_source.CurrentReleaseName}";

			if (key == _releaseCheckedFor)
				return;

			_releaseCheckedFor = key;

			var release = await _source.FetchCurrentReleaseAsync();

			if (key != _releaseCheckedFor)
				return;

			_releaseExists = release != null;

			// The list of the dropdown does not always carry the id: the release read here does, and it is
			// what the publish has to target.
			if (release != null) {
				_selectedRelease = release;

				if (_source.Release == 0 && release.Id != 0)
					_source.Release = release.Id;
			}

			RefreshSaveNoteState();
			RefreshReleaseLabel(_releaseExists, release?.Name);
			RefreshReleaseId(release);
		}

		private async UniTask PublishAsync() {
			if (_publishing)
				return;

			_publishing = true;
			_publish.SetEnabled(false);
			_resultContainer.style.display = DisplayStyle.None;
			_progressContainer.style.display = DisplayStyle.Flex;
			_progress.value = 0;
			_status.text = AssetLocalization.Text("assets.builder.preparing");
			_reprint?.Resume();

			try {
				var result = await AssetPublisher.Publish(new AssetPublishRequest {
					Server = _source.Server,
					Endpoint = _source.Endpoint,
					Asset = _source.AssetRef,
					Release = _source.Release != 0
						? _source.Release
						: _selectedRelease?.Id ?? 0,
					ReleaseNote = _source.ReleaseNote,
					ReleaseTitle = _source.ReleaseTitle,
					ReleaseName = _source.CurrentReleaseName,
					ReleaseId = _source.CurrentReleaseId,
					Channel = _source.ReleaseChannel,
					Engine = EngineExtensions.CurrentEngine,
					Platforms = _platforms.value,
					Builder = _source.Builder,
					Constraints = _source.Constraints,
					State = _source.State,
					AutoVersion = AssetPublishSettings.Get(_source.Panel, "auto_version", false),
					StrictVersion = AssetPublishSettings.Get(_source.Panel, "strict_version", false),
					Progress = (progress, message) => {
						_pendingProgress = Mathf.Clamp01(progress) * 100f;
						_pendingStatus   = message;
						_needReprint     = true;
					},
					Status = message => {
						if (!string.IsNullOrEmpty(message)) {
							_pendingStatus = message;
							_needReprint   = true;
						}
					},
					OnVersionResolved = version => {
						_source.Release = version;
						_source.OnVersionResolved(version);
						RefreshReleaseLabel(true);
					}
				});

				_status.text = result.Message;
				_progress.value = result.Success ? 100 : 0;

				_progressContainer.style.display = DisplayStyle.None;

				ShowResult(result.Success, result.Message);

				if (result.Success) {
					_source.OnPublished(result);
					await _source.RefreshAsync();
				}
			} catch (Exception ex) {
				Logger.LogError(new Exception("Publish failed", ex), tag: LogTag);

				_progressContainer.style.display = DisplayStyle.None;

				ShowResult(false, AssetLocalization.Text("assets.publisher.publish_failed", ex.Message));
			} finally {
				_publishing = false;
				_reprint?.Pause();
				ApplyPendingReprint();
				_publish.SetEnabled(_source.Attached != null && AssetNotificationHelper.Allowed);
			}
		}

		/// <summary>
		/// Pushes the last progress text/ratio received to the UI, at most once per
		/// <see cref="REPRINT_INTERVAL_MS"/>. The publish reports a message per scanned element; updating the
		/// labels on each one costs a layout per message and slows the whole operation down.
		/// </summary>
		private void ApplyPendingReprint() {
			if (!_needReprint)
				return;

			_needReprint = false;

			if (_progress != null)
				_progress.value = _pendingProgress;

			if (_status != null && _pendingStatus != null)
				_status.text = _pendingStatus;
		}

		/// <summary>
		/// Shows the outcome sheet: the heading is the keyword of the result (green or red), the message
		/// under it keeps the normal text colour.
		/// </summary>
		private void ShowResult(bool success, string message) {
			_resultSuccess.style.display = success ? DisplayStyle.Flex : DisplayStyle.None;
			_resultFailed.style.display = success ? DisplayStyle.None : DisplayStyle.Flex;
			_result.text = message;

			_resultContainer.style.display = DisplayStyle.Flex;
		}
	}
}
