using UnityEngine.UIElements;

namespace Nox.Assets.Editor {
	/// <summary>
	/// The modal layout the builder and publisher panels share, taken from the old per-mod UXML
	/// (<c>Assets/avatar/panels/*.uxml</c> of nox.avatars and nox.worlds): a full-size layer laid over
	/// the panel, dimmed with <c>bg-modal</c>, carrying a sheet pinned at its bottom
	/// (<c>bg-default</c>, top rule, rounded top corners) that the panel fills.
	/// </summary>
	internal static class AssetPanelOverlay {
		/// <summary>
		/// Builds the layer (hidden by default, the caller shows it with
		/// <see cref="DisplayStyle.Flex"/>) and returns the sheet to fill.
		/// </summary>
		internal static VisualElement Build(out VisualElement sheet) {
			var overlay = new VisualElement {
				style = {
					position = Position.Absolute,
					top      = 0,
					right    = 0,
					bottom   = 0,
					left     = 0,
					display  = DisplayStyle.None
				}
			};
			overlay.AddToClassList("bg-modal");
			overlay.Add(new VisualElement { style = { flexGrow = 1 } });

			sheet = new VisualElement();
			sheet.AddToClassList("bg-default");
			sheet.AddToClassList("p-8");
			sheet.AddToClassList("pb-16");
			sheet.AddToClassList("border-t");
			sheet.AddToClassList("rounded-t-lg");

			overlay.Add(sheet);

			return overlay;
		}

		/// <summary>Heading of a sheet: centred title over a rule.</summary>
		internal static VisualElement Heading(VisualElement title) {
			var heading = new VisualElement();
			heading.AddToClassList("border-b");
			heading.AddToClassList("mb-8");
			heading.AddToClassList("pb-8");
			heading.Add(title);

			return heading;
		}
	}
}
