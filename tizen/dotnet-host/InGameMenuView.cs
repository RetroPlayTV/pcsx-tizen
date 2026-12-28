using System;
using System.Collections.Generic;
using Tizen.NUI;
using static PcsxTizenTv.UiLocale;
using Tizen.NUI.BaseComponents;

namespace PcsxTizenTv;

/// <summary>Menu in-game — save states (4 slots) + confirmação ao sair.</summary>
internal sealed class InGameMenuView
{
    private enum Pane
    {
        Main,
        Video,
        Library,
        ConfirmLeave,
        ConfirmLoad,
        ConfirmOverwrite,
        ConfirmDelete,
        ResumeOffer,
        SlotPicker,
    }

    internal enum LeaveTarget
    {
        Library,
        ExitApp,
    }

    internal enum SlotPickMode
    {
        None,
        Save,
        Load,
        Delete,
        Leave,
    }

    private readonly View _root;
    private readonly View _panel;
    private readonly TextLabel _title;
    private readonly TextLabel _hint;
    private readonly List<TextLabel> _rows = new();
    private Pane _pane = Pane.Main;
    private int _selected, _mainSelection;
    private readonly TextLabel _buttons = new()
    {
        TextColor = UiTheme.Ice,
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
    };
    internal bool IsVideoPane => _pane == Pane.Video;
    private readonly List<VideoOption> _videoRows = new();
    private bool _previewHidden;
    private LeaveTarget _leaveTarget = LeaveTarget.Library;
    private bool _canSaveState;
    private bool _hasSaveFile;
    private string? _gamePath;
    private SlotPickMode _slotPickMode = SlotPickMode.None;
    private Pane _returnPaneAfterSlots = Pane.Main;

    internal InGameMenuView()
    {
        _root = new View
        {
            BackgroundColor = UiTheme.MenuScrim,
            WidthResizePolicy = ResizePolicyType.FillToParent,
            HeightResizePolicy = ResizePolicyType.FillToParent,
        };
        _panel = new View
        {
            BackgroundColor = UiTheme.MenuPanel,
            BorderlineWidth = 2,
            BorderlineColor = UiTheme.FocusBorder,
            WidthResizePolicy = ResizePolicyType.Fixed,
            HeightResizePolicy = ResizePolicyType.Fixed,
        };
        _title = new TextLabel
        {
            Text = UiStrings.PauseMenuTitle,
            PointSize = 32f,
            TextColor = UiTheme.TextPrimary,
            HorizontalAlignment = HorizontalAlignment.Begin,
            Padding = new Extents(28, 28, 20, 8),
        };
        _hint = new TextLabel
        {
            Text = UiStrings.PauseMenuHint,
            PointSize = 15f,
            TextColor = UiTheme.TextMuted,
            HorizontalAlignment = HorizontalAlignment.Begin,
            Padding = new Extents(28, 28, 4, 16),
        };
        _panel.Add(_title);
        _panel.Add(_hint);
        _root.Add(_panel);
        _root.Add(_buttons);
        _root.Hide();
    }

    internal View Root => _root;
    internal bool IsOpen { get; private set; }
    internal LeaveTarget PendingLeaveTarget => _leaveTarget;
    internal SlotPickMode ActiveSlotPick => _slotPickMode;
    internal int PendingSlot { get; private set; } = -1;
    internal VideoOptionId PendingVideoOption { get; private set; }

    internal bool IsConfirmPane =>
        _pane is Pane.ConfirmLeave or Pane.ConfirmLoad or Pane.ConfirmOverwrite
            or Pane.ConfirmDelete or Pane.ResumeOffer;

    internal void SetSaveStateContext(bool canSave, string? gamePath)
    {
        _canSaveState = canSave;
        _gamePath = gamePath;
        _hasSaveFile = GameSaveStateStore.AnyHasSave(gamePath);
        if (IsOpen && _pane == Pane.Main)
            RebuildRows();
    }

    internal void Open() => OpenPane(Pane.Main);

    internal void OpenLibrarySettings() => OpenPane(Pane.Library);

    internal void OpenLeaveConfirm(LeaveTarget target)
    {
        _leaveTarget = target;
        SetPreview(false);
        OpenPane(Pane.ConfirmLeave);
    }

    internal void OpenResumeOffer(string? gamePath)
    {
        _gamePath = gamePath;
        OpenPane(Pane.ResumeOffer);
    }

    private void OpenPane(Pane pane)
    {
        _pane = pane;
        _mainSelection = 0;
        _selected = pane == Pane.ConfirmLeave ? 2 : 0;
        RebuildRows();
        IsOpen = true;
        _root.Show();
        _root.Raise();
        Layout(Window.Instance.WindowSize);
    }

    internal void Close()
    {
        IsOpen = false;
        SetPreview(false);
        _root.Hide();
        _pane = Pane.Main;
        _slotPickMode = SlotPickMode.None;
        PendingSlot = -1;
        _hint.Text = UiStrings.PauseMenuHint;
    }

    internal void RefreshLocalized()
    {
        if (!IsOpen)
            return;
        _hint.Text = UiStrings.PauseMenuHint;
        RebuildRows();
    }

    internal void Layout(Size2D size)
    {
        var videoPane = _pane is Pane.Video;
        float scale = Math.Min(size.Width / 1920f, size.Height / 1080f);
        int Px(int n) => (int)Math.Round(scale * n);
        var width = videoPane ? 1120 : 920;
        var rowsPerPage = _pane == Pane.Main ? 8 : 7;
        var start = _selected / rowsPerPage * rowsPerPage;
        var visible = Math.Min(rowsPerPage, _rows.Count - start);
        if (videoPane)
        {
            _title.Text = UiStrings.PaneVideo + $"     {start / rowsPerPage + 1}/{(_rows.Count + rowsPerPage - 1) / rowsPerPage}";
            _hint.Text = _selected < _videoRows.Count ? _videoRows[_selected].Description : "";
        }
        var height = 258 + visible * 88;
        _buttons.PixelSize = Px(25);
        _buttons.Size = new Size(Px(width - 48), Px(54));
        _buttons.Position = new Position(Px(120), (size.Height + Px(height)) / 2 - Px(68));
        _buttons.Text = _pane switch
        {
            Pane.Main => $"{UiStrings.Choose}    {UiStrings.ConfirmKey}    {UiStrings.BackKey} {UiStrings.PauseResume}",
            Pane.Video => $"↑↓    {UiStrings.Pages}    {UiStrings.ConfirmKey}    {UiStrings.GoBack}",
            Pane.ResumeOffer => $"{UiStrings.Choose}    {UiStrings.ConfirmKey}    {UiStrings.BackKey} " +
                Pick("Sem save", "New game", "Sin partida"),
            _ => $"{UiStrings.Choose}    {UiStrings.ConfirmKey}    {UiStrings.GoBack}",
        };
        if (_previewHidden) ShowPreviewGuide();
        _panel.Position = new Position(Px(96), (size.Height - Px(height)) / 2);
        _panel.Size = new Size(Px(width), Px(height));
        _panel.CornerRadius = Px(28);
        _panel.BorderlineWidth = 0;
        _title.Position = new Position(Px(30), Px(16));
        _title.Size = new Size(Px(width - 60), Px(78));
        _title.Padding = new Extents(0, 0, 0, 0);
        _title.VerticalAlignment = VerticalAlignment.Center;
        _title.PixelSize = Px(38);
        _hint.Position = new Position(Px(32), Px(height - 150));
        _hint.Size = new Size(Px(width - 64), Px(80));
        _hint.Padding = new Extents(0, 0, 0, 0);
        _hint.PixelSize = Px(23);
        _hint.MultiLine = true;
        _hint.Ellipsis = true;
        for (var i = 0; i < _rows.Count; i++)
        {
            var row = _rows[i];
            if (i < start || i >= start + visible) { row.Hide(); continue; }
            row.Show();
            row.Position = new Position(Px(30), Px(104 + (i - start) * 88));
            row.Size = new Size(Px(width - 60), Px(76));
            row.CornerRadius = Px(14);
            row.PixelSize = Px(29);
        }
    }

    internal bool StepPage(int delta)
    {
        if (_pane != Pane.Video) return Move(delta);
        if (_previewHidden || _rows.Count == 0) return false;
        _selected = TvNavigation.Page(_selected, delta, _rows.Count, 7);
        RefreshSelection();
        Layout(Window.Instance.WindowSize);
        return true;
    }

    internal bool Move(int delta)
    {
        if (_rows.Count == 0 || _previewHidden)
            return false;
        _selected = TvNavigation.Step(_selected, delta, _rows.Count);
        RefreshSelection();
        Layout(Window.Instance.WindowSize);
        return true;
    }

    internal MenuAction Activate()
    {
        if (_previewHidden) { SetPreview(false); return MenuAction.None; }
        if (_rows.Count == 0)
            return MenuAction.None;
        if (_pane == Pane.Video)
        {
            if (_selected >= _videoRows.Count) { Back(); return MenuAction.None; }
            var id = _videoRows[_selected].Id;
            if (id == VideoOptionId.Preview) { SetPreview(true); return MenuAction.None; }
            PendingVideoOption = id;
            return MenuAction.CycleVideoOption;
        }
        if (_pane == Pane.Main) _mainSelection = _selected;
        var label = StripFocus(_rows[_selected].Text);
        return _pane switch
        {
            Pane.Main => ActivateMain(label),
            Pane.Library => ActivateLibrary(label),
            Pane.ConfirmLeave => _selected switch
            {
                0 => _canSaveState ? EnterSlotPicker(SlotPickMode.Leave) : MenuAction.None,
                1 => MenuAction.LeaveWithoutSaveState,
                _ => Back(),
            },
            Pane.ConfirmLoad => _selected == 0 ? MenuAction.LoadStateFromSlot : Back(),
            Pane.ConfirmOverwrite => _selected == 0 ? MenuAction.SaveStateToSlot : Back(),
            Pane.ConfirmDelete => _selected == 0 ? MenuAction.DeleteStateSlot : Back(),
            Pane.ResumeOffer => _selected switch
            {
                0 => MenuAction.ResumeFromState,
                1 => EnterSlotPicker(SlotPickMode.Load),
                _ => MenuAction.StartWithoutState,
            },
            Pane.SlotPicker => _selected == GameSaveStateStore.SlotCount ? Back() : ActivateSlotPicker(_selected),
            _ => MenuAction.None,
        };
    }

    internal MenuAction Back()
    {
        if (_previewHidden) { SetPreview(false); return MenuAction.None; }
        if (_pane == Pane.Main)
            return MenuAction.Resume;
        if (_pane == Pane.Library)
            return MenuAction.CloseOverlay;
        if (_pane == Pane.ResumeOffer)
            return MenuAction.StartWithoutState;
        if (_pane is Pane.ConfirmOverwrite or Pane.ConfirmDelete or Pane.ConfirmLoad)
        {
            _pane = Pane.SlotPicker;
            _selected = PendingSlot;
            RebuildRows();
        }
        else if (_pane == Pane.SlotPicker && _returnPaneAfterSlots != Pane.Main)
        {
            _pane = _returnPaneAfterSlots;
            _selected = _pane == Pane.ResumeOffer ? 1 : 0;
            _slotPickMode = SlotPickMode.None;
            RebuildRows();
        }
        else ReturnToMain();
        return MenuAction.None;
    }

    internal bool IsLibraryPane => _pane == Pane.Library;

    private MenuAction ActivateMain(string label)
    {
        if (label == UiStrings.PauseResume)
            return MenuAction.Resume;
        if (label == UiStrings.PauseSaveSlot || label == UiStrings.PauseSaveSlotNo)
            return EnterSlotPicker(SlotPickMode.Save);
        if (label == UiStrings.PauseLoadSlot || label == UiStrings.PauseLoadSlotEmpty)
            return _hasSaveFile ? EnterSlotPicker(SlotPickMode.Load) : MenuAction.None;
        if (label == UiStrings.PauseDeleteSlot || label == UiStrings.PauseDeleteSlotEmpty)
            return _hasSaveFile ? EnterSlotPicker(SlotPickMode.Delete) : MenuAction.None;
        if (label.StartsWith(UiStrings.PauseFastForwardPrefix, StringComparison.Ordinal))
            return MenuAction.CycleFastForward;
        if (label == UiStrings.PauseVideoOpts)
            return Enter(Pane.Video);
        if (label == UiStrings.PauseLibrary)
            return EnterLeaveConfirm(LeaveTarget.Library);
        if (label == UiStrings.PauseExit)
            return EnterLeaveConfirm(LeaveTarget.ExitApp);
        return MenuAction.None;
    }

    private MenuAction EnterSlotPicker(SlotPickMode mode)
    {
        if (mode == SlotPickMode.Save && !_canSaveState)
            return MenuAction.None;
        _returnPaneAfterSlots = _pane;
        _slotPickMode = mode;
        _pane = Pane.SlotPicker;
        _selected = 0;
        RebuildRows();
        return MenuAction.None;
    }

    private MenuAction ActivateSlotPicker(int slot)
    {
        PendingSlot = slot;

        switch (_slotPickMode)
        {
            case SlotPickMode.Save:
            case SlotPickMode.Leave:
                if (GameSaveStateStore.SlotExists(_gamePath, slot))
                {
                    _pane = Pane.ConfirmOverwrite;
                    _selected = 1;
                    RebuildRows();
                    return MenuAction.None;
                }

                return MenuAction.SaveStateToSlot;
            case SlotPickMode.Load:
                if (!GameSaveStateStore.SlotExists(_gamePath, slot))
                    return MenuAction.None;
                _pane = Pane.ConfirmLoad;
                _selected = 1;
                RebuildRows();
                return MenuAction.None;
            case SlotPickMode.Delete:
                if (!GameSaveStateStore.SlotExists(_gamePath, slot))
                    return MenuAction.None;
                _pane = Pane.ConfirmDelete;
                _selected = 1;
                RebuildRows();
                return MenuAction.None;
            default:
                return MenuAction.None;
        }
    }

    private MenuAction EnterLeaveConfirm(LeaveTarget target)
    {
        _leaveTarget = target;
        _pane = Pane.ConfirmLeave;
        _selected = 2;
        RebuildRows();
        return MenuAction.None;
    }

    private void SetPreview(bool hidden)
    {
        _previewHidden = hidden;
        _root.BackgroundColor = hidden ? Color.Transparent : UiTheme.MenuScrim;
        if (hidden)
        {
            _panel.Hide();
            ShowPreviewGuide();
        }
        else
        {
            _panel.Show();
            _buttons.BackgroundColor = Color.Transparent;
            if (IsOpen) Layout(Window.Instance.WindowSize);
        }
    }

    private void ShowPreviewGuide()
    {
        _buttons.BackgroundColor = UiTheme.MenuPanel;
        _buttons.Text = UiStrings.FooterAbout;
    }

    private MenuAction ActivateLibrary(string label)
    {
        if (label.StartsWith(UiStrings.Back, StringComparison.Ordinal))
            return MenuAction.CloseOverlay;
        if (label.StartsWith(UiStrings.RowVideoSampling, StringComparison.Ordinal))
            return MenuAction.CycleSampling;
        if (label.StartsWith(UiStrings.RowVideoAspect, StringComparison.Ordinal))
            return MenuAction.CycleAspect;
        return MenuAction.None;
    }

    private MenuAction Enter(Pane p)
    {
        _pane = p;
        _selected = 0;
        RebuildRows();
        return MenuAction.None;
    }

    private void RebuildRows()
    {
        foreach (var row in _rows)
        {
            _panel.Remove(row);
            row.Dispose();
        }
        _rows.Clear();

        _title.Text = _pane switch
        {
            Pane.Video => UiStrings.PaneVideo,
            Pane.Library => UiStrings.PaneLibrary,
            Pane.ConfirmLeave => _leaveTarget == LeaveTarget.ExitApp
                ? Pick("Sair do aplicativo?", "Exit the app?", "¿Salir de la aplicación?")
                : Pick("Voltar à biblioteca?", "Return to library?", "¿Volver a la biblioteca?"),
            Pane.ConfirmLoad => Pick("Carregar", "Load", "Cargar") + $" slot {PendingSlot + 1}?",
            Pane.ConfirmOverwrite => Pick("Substituir", "Overwrite", "Sobrescribir") + $" slot {PendingSlot + 1}?",
            Pane.ConfirmDelete => Pick("Apagar", "Delete", "Borrar") + $" slot {PendingSlot + 1}?",
            Pane.ResumeOffer => Pick("Continuar o jogo?", "Continue game?", "¿Continuar la partida?"),
            Pane.SlotPicker => _slotPickMode switch
            {
                SlotPickMode.Save => UiStrings.PauseSaveSlot,
                SlotPickMode.Load => UiStrings.PauseLoadSlot,
                SlotPickMode.Delete => UiStrings.PauseDeleteSlot,
                SlotPickMode.Leave => Pick("Salvar antes de sair", "Save before leaving", "Guardar antes de salir"),
                _ => "Slots",
            },
            Pane.Main => UiLocale.Pick("Jogo pausado", "Game paused", "Juego en pausa"),
            _ => UiStrings.PaneMenu,
        };

        _hint.Text = "";
        switch (_pane)
        {
            case Pane.Main:
                _hint.Text = UiStrings.PauseMenuHint;
                AddRow(RowText(UiStrings.PauseResume));
                AddRow(RowText(_canSaveState ? UiStrings.PauseSaveSlot : UiStrings.PauseSaveSlotNo));
                AddRow(RowText(_hasSaveFile ? UiStrings.PauseLoadSlot : UiStrings.PauseLoadSlotEmpty));
                AddRow(RowText(_hasSaveFile ? UiStrings.PauseDeleteSlot : UiStrings.PauseDeleteSlotEmpty));
                AddRow(RowText($"{UiStrings.PauseFastForwardPrefix} ({FastForwardStore.Label})"));
                AddRow(RowText(UiStrings.PauseVideoOpts));
                AddRow(RowText(UiStrings.PauseLibrary));
                AddRow(RowText(UiStrings.PauseExit));
                break;
            case Pane.SlotPicker:
                for (var i = 0; i < GameSaveStateStore.SlotCount; i++)
                    AddRow(RowText(GameSaveStateStore.RowLabel(_gamePath, i)));
                AddRow(RowText(UiStrings.Back));
                break;
            case Pane.ConfirmLeave:
                AddRow(RowText(_canSaveState ? Pick("Salvar e sair", "Save and leave", "Guardar y salir") : UiStrings.PauseSaveSlotNo));
                AddRow(RowText(Pick("Sair sem salvar", "Leave without saving", "Salir sin guardar")));
                AddRow(RowText(UiStrings.Cancel));
                _hint.Text = Pick("O cartão de memória continua automático.", "Memory card saves remain automatic.",
                    "La tarjeta de memoria sigue siendo automática.");
                break;
            case Pane.ConfirmLoad:
            case Pane.ConfirmOverwrite:
            case Pane.ConfirmDelete:
                _hint.Text = _pane == Pane.ConfirmLoad
                    ? Pick("O progresso atual será perdido.", "Current progress will be lost.", "Se perderá el progreso actual.")
                    : Pick("Esta ação é irreversível.", "This cannot be undone.", "Esta acción es irreversible.");
                AddRow(RowText(UiStrings.Yes));
                AddRow(RowText(UiStrings.Cancel));
                break;
            case Pane.ResumeOffer:
            {
                var slot = GameSaveStateStore.GetResumeSlot(_gamePath);
                AddRow(RowText(UiStrings.PauseResume + (slot >= 0 ? $" · Slot {slot + 1}" : "")));
                AddRow(RowText(Pick("Escolher slot", "Choose slot", "Elegir slot")));
                AddRow(RowText(Pick("Começar do zero", "Start new game", "Empezar de cero")));
                break;
            }
            case Pane.Library:
                AddRow(RowText($"{UiStrings.RowVideoSampling} — {VideoUpscaleStore.Label}"));
                AddRow(RowText($"{UiStrings.RowVideoAspect} — {AspectModeStore.Label}"));
                AddRow(RowText(UiStrings.Back));
                _hint.Text = UiStrings.PauseVideoInGameHint;
                break;
            case Pane.Video:
                _videoRows.Clear();
                _videoRows.AddRange(VideoOptionCatalog.List(null, true));
                foreach (var option in _videoRows) AddRow(RowText(option.Label));
                AddRow(RowText(UiStrings.Back));
                _selected = Math.Min(_selected, _rows.Count - 1);
                _hint.Text = UiStrings.PauseVideoInGameHint;
                break;
            default:
                AddRow(RowText(UiStrings.Back));
                break;
        }

        RefreshSelection();
        Layout(Window.Instance.WindowSize);
    }

    internal void NoteHint(string text) => _hint.Text = text;

    internal void ReturnToMain()
    {
        _pane = Pane.Main;
        _slotPickMode = SlotPickMode.None;
        _selected = _mainSelection;
        RebuildRows();
    }

    internal void RefreshFastForwardRow()
    {
        if (_pane != Pane.Main)
            return;
        for (var i = 0; i < _rows.Count; i++)
        {
            var raw = StripFocus(_rows[i].Text);
            if (!raw.StartsWith(UiStrings.PauseFastForwardPrefix, StringComparison.Ordinal))
                continue;
            var on = i == _selected;
            var next = $"{UiStrings.PauseFastForwardPrefix} ({FastForwardStore.Label})";
            _rows[i].Text = on ? "▶  " + next : next;
            return;
        }
    }

    internal void RefreshVideoPane()
    {
        if (_pane is not (Pane.Video))
            return;
        RebuildRows();
    }

    private TextLabel RowText(string text) => new()
    {
        Text = text,
        PointSize = _pane is Pane.Video ? 19f : 22f,
        Ellipsis = true,
        TextColor = UiTheme.TextPrimary,
        BackgroundColor = Color.Transparent,
        VerticalAlignment = VerticalAlignment.Center,
        HorizontalAlignment = HorizontalAlignment.Begin,
        Padding = new Extents(12, 12, 8, 8),
    };

    private void AddRow(TextLabel row)
    {
        _panel.Add(row);
        _rows.Add(row);
    }

    internal void RefreshLibraryPane()
    {
        if (_pane != Pane.Library)
            return;
        RebuildRows();
    }

    private void RefreshSelection()
    {
        for (var i = 0; i < _rows.Count; i++)
        {
            var on = i == _selected;
            var raw = StripFocus(_rows[i].Text);
            _rows[i].Text = on ? "▶  " + raw : raw;
            _rows[i].BackgroundColor = on ? UiTheme.MenuRowFocus : UiTheme.MenuRowIdle;
            _rows[i].BorderlineWidth = on ? 3f : 0f;
            _rows[i].BorderlineColor = on ? UiTheme.FocusRing : UiTheme.ShelfShadow;
            _rows[i].TextColor = on ? UiTheme.TextPrimary : UiTheme.TextMuted;
        }
    }

    private static string StripFocus(string? text)
    {
        if (string.IsNullOrEmpty(text))
            return "";
        var t = text.TrimStart();
        if (t.StartsWith("▶", StringComparison.Ordinal))
            return t.TrimStart('▶', ' ', '\u203a').TrimStart();
        return text;
    }
}

internal enum MenuAction
{
    None,
    Resume,
    CycleFastForward,
    CycleSampling,
    CycleAspect,
    CycleScanlines,
    CycleScanlineStrength,
    CycleScanlineThickness,
    CycleVideoOutputFps,
    CycleRenderProfile,
    ToggleHudMetrics,
    CycleVideoOption,
    SaveProfile,
    CycleRomSource,
    CloseOverlay,
    SaveStateToSlot,
    LoadStateFromSlot,
    DeleteStateSlot,
    LeaveWithoutSaveState,
    ResumeFromState,
    StartWithoutState,
}
