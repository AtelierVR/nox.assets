using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UIElements;

namespace Nox.Assets.Editor {
	/// <summary>
	/// Choice popup: a large button showing the current selection, opening a
	/// <see cref="PopupWindow"/> with one row per choice.
	/// <para>
	/// Used instead of a <see cref="PopupField{T}"/> because the generic Unity dropdown cannot be
	/// styled (it stays thin next to the other <c>large</c> fields), cannot disable a row nor follow
	/// the language pack. A row can be disabled with its own tooltip (<see cref="CanSelect"/>,
	/// <see cref="RowTooltip"/>), a note can sit under the rows (<see cref="Footer"/>) and the text of
	/// the button is customizable (<see cref="Summary"/>).
	/// </para>
	/// <para>
	/// One class covers both shapes: <c>multiple</c> makes a row toggle instead of picking the single
	/// value exposed by <see cref="Value"/>. The value shape expected by the rest of the editor (a
	/// single value, an array...) is added by the caller — <see cref="PlatformPopupField"/> implements
	/// <see cref="INotifyValueChanged{T}"/> on top of <see cref="SelectionChanged"/> — because a class
	/// cannot implement two <see cref="INotifyValueChanged{T}"/> without making the
	/// <c>RegisterValueChangedCallback</c> overloads ambiguous.
	/// </para>
	/// </summary>
	public class ChoicePopupField<T> : VisualElement {
		private const int RowHeight = 20;

		private readonly Button          _button    = new();
		private readonly List<T>         _choices   = new();
		private readonly List<T>         _selection = new();
		private readonly Func<T, string> _label;
		private readonly bool            _multiple;

		private Func<string> _summary;

		/// <param name="label">Text of a choice (re-read on every refresh, so it follows the language).</param>
		/// <param name="multiple">Whether a row toggles (<c>true</c>) or picks the single value.</param>
		public ChoicePopupField(Func<T, string> label, bool multiple = false) {
			_label    = label ?? (choice => Convert.ToString(choice));
			_multiple = multiple;

			AddToClassList("choice-popup-field");

			_button.AddToClassList("large");
			_button.style.alignSelf = Align.Stretch;
			_button.clicked        += Open;

			Add(_button);
			RefreshSummary();
		}

		/// <summary>Values offered by the popup, in display order.</summary>
		public IReadOnlyList<T> Choices
			=> _choices;

		/// <summary>Current selection, in the order it was picked.</summary>
		public IReadOnlyList<T> Selection
			=> _selection;

		/// <summary>Whether the field takes several values; a row then toggles instead of picking.</summary>
		public bool Multiple
			=> _multiple;

		/// <summary>The picked choice, or <c>default</c> when nothing is selected (single-value fields).</summary>
		public T Value {
			get => _selection.Count > 0 ? _selection[0] : default;
			set => SetSelection(new[] { value });
		}

		/// <summary>Whether a row can be picked; a disabled row keeps its label and tooltip.</summary>
		public Func<T, bool> CanSelect { get; set; }

		/// <summary>Tooltip of a row: usually why it is disabled, or what picking it does.</summary>
		public Func<T, string> RowTooltip { get; set; }

		/// <summary>Note shown under the rows, or <c>null</c> for none.</summary>
		public Func<string> Footer { get; set; }

		/// <summary>Text of the button, or <c>null</c> to list the selected labels.</summary>
		public Func<string> Summary {
			get => _summary;
			set {
				_summary = value;
				RefreshSummary();
			}
		}

		/// <summary>Raised when a row (or <see cref="Value"/>) changed the selection, with the previous one.</summary>
		public readonly UnityEvent<IReadOnlyList<T>> SelectionChanged = new();

		/// <summary>Replaces the offered values; the current selection is untouched.</summary>
		public void SetChoices(IEnumerable<T> choices) {
			_choices.Clear();

			if (choices != null)
				_choices.AddRange(choices);

			RefreshSummary();
		}

		/// <summary>Changes the selection without raising <see cref="SelectionChanged"/>.</summary>
		public void SetSelectionWithoutNotify(IEnumerable<T> selection) {
			// Materialized first: the caller may pass the current selection back.
			var next = selection?.ToArray() ?? Array.Empty<T>();

			_selection.Clear();
			_selection.AddRange(next);
			RefreshSummary();
		}

		/// <summary>Changes the selection and raises <see cref="SelectionChanged"/> when it differs.</summary>
		public void SetSelection(IEnumerable<T> selection) {
			var previous = _selection.ToArray();

			SetSelectionWithoutNotify(selection);

			if (previous.SequenceEqual(_selection))
				return;

			SelectionChanged.Invoke(previous);
		}

		private void Open() {
			if (!enabledSelf || _choices.Count == 0)
				return;

			UnityEditor.PopupWindow.Show(_button.worldBound, new Content(this));
		}

		private void Pick(T choice, bool selected) {
			var previous = _selection.ToArray();

			if (_multiple) {
				if (selected) {
					if (!_selection.Contains(choice))
						_selection.Add(choice);
				} else
					_selection.Remove(choice);
			} else {
				_selection.Clear();
				_selection.Add(choice);
			}

			RefreshSummary();

			if (!previous.SequenceEqual(_selection))
				SelectionChanged.Invoke(previous);
		}

		/// <summary>Re-reads the text of the button (selection, summary or language changed).</summary>
		private void RefreshSummary()
			=> _button.text = _summary != null
				? _summary()
				: string.Join(", ", _selection.Select(_label));

		/// <summary>Row of a choice: a toggle reflecting the selection, disabled when it cannot be picked.</summary>
		private VisualElement BuildRow(T choice, PopupWindowContent window) {
			var toggle = new Toggle(_label(choice)) {
				value = _selection.Contains(choice),
				style = { height = RowHeight }
			};

			var selectable = CanSelect == null || CanSelect(choice);

			toggle.SetEnabled(selectable);
			toggle.tooltip = RowTooltip?.Invoke(choice);

			if (selectable)
				toggle.RegisterValueChangedCallback(evt => {
					// A single choice is picked, never cleared: the checked row stays checked.
					if (!evt.newValue && !_multiple) {
						toggle.SetValueWithoutNotify(true);
						return;
					}

					Pick(choice, evt.newValue);

					if (!_multiple)
						window.editorWindow?.Close();
				});

			return toggle;
		}

		/// <summary>Window listing every choice; a row updates the selection.</summary>
		private class Content : PopupWindowContent {
			private readonly ChoicePopupField<T> _field;

			public Content(ChoicePopupField<T> field)
				=> _field = field;

			public override Vector2 GetWindowSize()
				=> new(
					Math.Max(_field._button.worldBound.width, 160f),
					(_field._choices.Count * RowHeight) + (_field.Footer == null ? 14f : 34f)
				);

			// UI Toolkit content: only CreateGUI is used.
			public override void OnGUI(Rect rect) { }

			public override VisualElement CreateGUI() {
				var root = new VisualElement {
					style = {
						paddingTop    = 6,
						paddingBottom = 6,
						paddingLeft   = 8,
						paddingRight  = 8
					}
				};

				foreach (var choice in _field._choices.ToArray())
					root.Add(_field.BuildRow(choice, this));

				if (_field.Footer != null)
					root.Add(new Label(_field.Footer()) {
						style = {
							marginTop  = 6,
							opacity    = 0.7f,
							whiteSpace = WhiteSpace.Normal
						}
					});

				return root;
			}
		}
	}
}
