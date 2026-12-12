using System;
using System.Collections.Generic;
using System.Linq;
using Nox.CCK.Utils;
using UnityEngine.UIElements;

namespace Nox.Assets.Editor {
	/// <summary>
	/// Multi-select platform picker: displays the selected platforms and opens the popup of
	/// <see cref="ChoicePopupField{T}"/>. An asset publishes one variant (build + file) per selected
	/// platform, so this is a multi-selection; build targets the editor cannot compile for are listed
	/// but disabled, and an empty selection means the current platform.
	/// <para>
	/// Shared by every publisher: the avatar and world panels used to carry their own copy.
	/// </para>
	/// </summary>
	public class PlatformPopupField : ChoicePopupField<Platform>, INotifyValueChanged<Platform[]> {
		public PlatformPopupField()
			: base(platform => platform.Display, multiple: true) {
			SetChoices(Selectable);

			CanSelect  = platform => platform.IsSupported();
			RowTooltip = platform => platform.IsSupported()
				? AssetLocalization.Text("assets.builder.platforms.select", platform.Display)
				: AssetLocalization.Text("assets.builder.platforms.unsupported", platform.Display);
			Footer     = () => AssetLocalization.Text("assets.builder.platforms.footer");
			Summary    = () => Selection.Count == 0
				? AssetLocalization.Text("assets.builder.platforms.current", PlatformExtensions.CurrentPlatform.Display)
				: string.Join(", ", Selection.Select(platform => platform.Display));

			SelectionChanged.AddListener(OnSelectionChanged);
		}

		/// <summary>Platforms offered by the picker (never <see cref="Platform.None"/>).</summary>
		private static IEnumerable<Platform> Selectable
			=> PlatformExtensions.All.Where(platform => platform != Platform.None);

		public Platform[] value {
			get => Selection.ToArray();
			set => SetValue(value);
		}

		/// <summary>Selected platforms, deduplicated and ordered like <see cref="PlatformExtensions.All"/>.</summary>
		public void SetValueWithoutNotify(Platform[] newValue)
			=> SetSelectionWithoutNotify(Normalize(newValue));

		/// <summary>Mirrors the rows selection into <see cref="INotifyValueChanged{T}"/> events.</summary>
		private void OnSelectionChanged(IReadOnlyList<Platform> previous) {
			// The rows append in click order: the value stays ordered like the platform list.
			SetSelectionWithoutNotify(Normalize(Selection));

			var before = Normalize(previous);
			var after  = value;

			if (before.SequenceEqual(after))
				return;

			using var evt = ChangeEvent<Platform[]>.GetPooled(before, after);
			evt.target = this;
			SendEvent(evt);
		}

		private void SetValue(Platform[] newValue) {
			var previous = value;
			SetSelectionWithoutNotify(Normalize(newValue));

			if (previous.SequenceEqual(value))
				return;

			using var evt = ChangeEvent<Platform[]>.GetPooled(previous, value);
			evt.target = this;
			SendEvent(evt);
		}

		private static Platform[] Normalize(IEnumerable<Platform> platforms)
			=> (platforms ?? Array.Empty<Platform>())
				.Where(platform => platform != Platform.None)
				.Distinct()
				.OrderBy(platform => Array.IndexOf(PlatformExtensions.All, platform))
				.ToArray();
	}
}
