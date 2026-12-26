using PcsxTizenTv;
using Xunit;

namespace PcsxTizenTv.Tests;

[Collection("SharedPadState")]
public sealed class ControllerMappingTests
{
    [Fact]
    public void Start_select_chord_opens_host_menu_regardless_of_press_order_and_waits_for_release()
    {
        var chord = (1 << PadState.Start) | (1 << PadState.Select);
        var startEdge = 1 << PadState.Start;
        var selectEdge = 1 << PadState.Select;

        Assert.True(PauseMenuChord.IsEdge(chord, startEdge));
        Assert.True(PauseMenuChord.IsEdge(chord, selectEdge));
        Assert.True(PauseMenuChord.IsHeld(chord));
        Assert.False(PauseMenuChord.IsHeld(1 << PadState.Start));
        Assert.Equal(0, PauseMenuChord.FilterForCore(chord));
        Assert.Equal(1 << PadState.A, PauseMenuChord.FilterForCore((1 << PadState.A) | chord));
        var startL = (1 << PadState.Start) | (1 << PadState.L);
        Assert.False(PauseMenuChord.IsEdge(startL, startEdge));
        Assert.False(PauseMenuChord.IsHeld(startL));
        Assert.Equal((1 << PadState.A) | startL, PauseMenuChord.FilterForCore((1 << PadState.A) | startL));
        Assert.False(PauseMenuChord.IsEdge(1 << PadState.Select, 1 << PadState.Select)
            || PauseMenuChord.IsEdge(1 << PadState.Start, 1 << PadState.Start));

        var gate = new PauseMenuChordGate();
        gate.Arm();
        Assert.True(gate.ShouldBlockMenuInput(chord, 0));
        Assert.True(gate.ShouldBlockMenuInput(1 << PadState.Start, 0));
        Assert.True(gate.ShouldBlockMenuInput(1 << PadState.Select, 0));
        Assert.True(gate.ShouldBlockMenuInput(0, 0));
        Assert.False(gate.ShouldBlockMenuInput(0, 0));
    }

    [Fact]
    public void Start_select_chord_works_when_the_two_sources_report_different_ports()
    {
        var port0 = 1 << PadState.Start;
        var port1 = 1 << PadState.Select;
        Assert.True(PauseMenuChord.IsEdgeAcrossPorts(port0, port1, port0, port1));
        Assert.True(PauseMenuChord.IsHeldAcrossPorts(port0, port1));

        var filtered = PauseMenuChord.FilterPortsForCore(port0 | (1 << PadState.A),
            port1 | (1 << PadState.Down));
        Assert.Equal(1 << PadState.A, filtered.Port0);
        Assert.Equal(1 << PadState.Down, filtered.Port1);

        var gate = new PauseMenuChordGate();
        gate.Arm();
        Assert.True(gate.ShouldBlockMenuInput(port0, port1));
        Assert.True(gate.ShouldBlockMenuInput(port0, 0));
        Assert.True(gate.ShouldBlockMenuInput(0, port1));
        Assert.True(gate.ShouldBlockMenuInput(0, 0));
        Assert.False(gate.ShouldBlockMenuInput(0, 0));
    }

    [Theory]
    [InlineData(ControllerInputMap.BtnSouth, PadState.B)]
    [InlineData(ControllerInputMap.BtnEast, PadState.A)]
    [InlineData(ControllerInputMap.BtnWest, PadState.Y)]
    [InlineData(ControllerInputMap.BtnNorth, PadState.X)]
    [InlineData(ControllerInputMap.BtnTl, PadState.L)]
    [InlineData(ControllerInputMap.BtnTr, PadState.R)]
    [InlineData(ControllerInputMap.BtnTl2, PadState.L2)]
    [InlineData(ControllerInputMap.BtnTr2, PadState.R2)]
    [InlineData(ControllerInputMap.BtnSelect, PadState.Select)]
    [InlineData(ControllerInputMap.BtnStart, PadState.Start)]
    [InlineData(ControllerInputMap.BtnThumbL, PadState.L3)]
    [InlineData(ControllerInputMap.BtnThumbR, PadState.R3)]
    [InlineData(ControllerInputMap.BtnDpadUp, PadState.Up)]
    [InlineData(ControllerInputMap.BtnDpadDown, PadState.Down)]
    [InlineData(ControllerInputMap.BtnDpadLeft, PadState.Left)]
    [InlineData(ControllerInputMap.BtnDpadRight, PadState.Right)]
    [InlineData(ControllerInputMap.BtnMode, PadState.Guide)]
    public void Linux_button_codes_cover_all_PS1_buttons_and_host_guide(int linuxCode, int expected)
    {
        Assert.Equal(expected, ControllerInputMap.FromLinuxButtonCode(linuxCode));
    }

    [Fact]
    public void Samsung_gamepad_properties_map_faces_select_and_start_to_PS1_positions()
    {
        var mask = ControllerInputMap.FromGamePadButtons(
            a: true, b: true, x: true, y: true, back: true, start: true);

        Assert.Equal((1 << PadState.B) | (1 << PadState.A) | (1 << PadState.Y)
            | (1 << PadState.X) | (1 << PadState.Select) | (1 << PadState.Start), mask);
        Assert.True(PauseMenuChord.IsHeld(mask));
    }

    [Fact]
    public void Joydev_button_numbers_use_the_kernel_button_map()
    {
        var map = new ushort[512];
        map[0] = ControllerInputMap.BtnNorth;
        map[1] = ControllerInputMap.BtnSouth;
        map[2] = ControllerInputMap.BtnTl2;
        map[3] = ControllerInputMap.BtnThumbR;

        Assert.Equal(PadState.X, ControllerInputMap.FromJoystickButton(0, map));
        Assert.Equal(PadState.B, ControllerInputMap.FromJoystickButton(1, map));
        Assert.Equal(PadState.L2, ControllerInputMap.FromJoystickButton(2, map));
        Assert.Equal(PadState.R3, ControllerInputMap.FromJoystickButton(3, map));
        Assert.Equal(-1, ControllerInputMap.FromJoystickButton(4, map));
        Assert.Equal(-1, ControllerInputMap.FromJoystickButton(0, null));
    }

    [Fact]
    public void Unmapped_joydev_nodes_do_not_consume_a_player_port()
    {
        var unknownButtons = new ushort[512];
        var unknownAxes = new byte[64];
        Assert.False(ControllerInputMap.IsUsableJoydevMap(unknownButtons, unknownAxes));

        unknownButtons[0] = ControllerInputMap.BtnSouth;
        Assert.True(ControllerInputMap.IsUsableJoydevMap(unknownButtons, null));

        var stickAxes = new byte[] { 0, 1 };
        Assert.True(ControllerInputMap.IsUsableJoydevMap(null, stickAxes));
        Assert.False(ControllerInputMap.IsUsableJoydevMap(null, new byte[] { 0 }));
    }

    [Fact]
    public void Shared_ui_uses_player_two_and_cross_confirms_consistently()
    {
        ResetPadState();
        PadState.SetEvdevConnected(0, true);
        PadState.SetEvdevConnected(1, true);
        PadState.SetButton(1, PadState.Down, true);
        Assert.Equal(1 << PadState.Down, PadState.UiBits);

        Assert.Equal(PadMenuAction.Confirm, PadMenuButtons.FromEdge(1 << PadState.B));
        Assert.Equal(PadMenuAction.Confirm, PadMenuButtons.FromEdge(1 << PadState.Start));
        Assert.Equal(PadMenuAction.Back, PadMenuButtons.FromEdge(1 << PadState.A));
        Assert.Equal(PadMenuAction.None, PadMenuButtons.FromEdge(1 << PadState.Down));
    }

    [Fact]
    public void Input_debug_line_distinguishes_api_evdev_and_key_sources()
    {
        ResetPadState();
        PadState.SetGamePadConnected(0, true);
        PadState.ApplyMask(0, 1 << PadState.X);
        PadState.SetEvdevConnected(0, true);
        PadState.SetButton(0, PadState.Down, true);
        PadState.ApplyKey("Down", 40, true);

        var line = PadState.InputDebugLine;
        Assert.Contains("g200", line);
        Assert.Contains("e020", line);
        Assert.Contains("k020", line);
        Assert.Contains("key:Down#40", line);
    }

    [Fact]
    public void Joydev_axis_numbers_use_the_kernel_axis_map()
    {
        var map = new byte[64];
        var cases = new (int Number, byte AbsCode, ControllerInputMap.Axis Expected)[]
        {
            (0, 4, ControllerInputMap.Axis.RightY),
            (1, 0, ControllerInputMap.Axis.LeftX),
            (2, 17, ControllerInputMap.Axis.DpadY),
            (3, 2, ControllerInputMap.Axis.LeftTrigger),
            (4, 5, ControllerInputMap.Axis.RightTrigger),
        };

        foreach (var item in cases)
        {
            map[item.Number] = item.AbsCode;
            Assert.Equal(item.Expected, ControllerInputMap.FromJoystickAxis(item.Number, map));
        }
    }

    [Fact]
    public void Linux_absolute_axes_cover_both_sticks_hat_and_triggers()
    {
        Assert.Equal(ControllerInputMap.Axis.LeftX, ControllerInputMap.FromLinuxAbsoluteAxis(0));
        Assert.Equal(ControllerInputMap.Axis.LeftY, ControllerInputMap.FromLinuxAbsoluteAxis(1));
        Assert.Equal(ControllerInputMap.Axis.RightX, ControllerInputMap.FromLinuxAbsoluteAxis(3));
        Assert.Equal(ControllerInputMap.Axis.RightY, ControllerInputMap.FromLinuxAbsoluteAxis(4));
        Assert.Equal(ControllerInputMap.Axis.DpadX, ControllerInputMap.FromLinuxAbsoluteAxis(16));
        Assert.Equal(ControllerInputMap.Axis.DpadY, ControllerInputMap.FromLinuxAbsoluteAxis(17));
        Assert.Equal(ControllerInputMap.Axis.None, ControllerInputMap.FromLinuxAbsoluteAxis(63));
    }

    [Fact]
    public void Absolute_axes_normalize_center_and_device_ranges()
    {
        Assert.Equal((short)-32767, ControllerInputMap.NormalizeCenteredAxis(-32768, -32768, 32767));
        Assert.Equal((short)32767, ControllerInputMap.NormalizeCenteredAxis(32767, -32768, 32767));
        Assert.Equal((short)0, ControllerInputMap.NormalizeCenteredAxis(0, -32768, 32767));
        Assert.Equal((short)-32767, ControllerInputMap.NormalizeCenteredAxis(0, 0, 255));
        Assert.Equal((short)32767, ControllerInputMap.NormalizeCenteredAxis(255, 0, 255));
        Assert.Equal((short)0, ControllerInputMap.NormalizeCenteredAxis(128, 0, 255, flat: 4));
    }

    [Fact]
    public void Small_joydev_hat_values_normalize_to_full_direction()
    {
        Assert.Equal((short)-32767, ControllerInputMap.NormalizeJoystickHat(-1));
        Assert.Equal((short)0, ControllerInputMap.NormalizeJoystickHat(0));
        Assert.Equal((short)32767, ControllerInputMap.NormalizeJoystickHat(1));
    }

    [Fact]
    public void Samsung_stick_y_maps_positive_up_and_negative_down()
    {
        Assert.Equal(1 << PadState.Up, ControllerInputMap.StickDirectionMask(0, 0.9f));
        Assert.Equal(1 << PadState.Down, ControllerInputMap.StickDirectionMask(0, -0.9f));
        Assert.Equal(1 << PadState.Left, ControllerInputMap.StickDirectionMask(-0.9f, 0));
        Assert.Equal(1 << PadState.Right, ControllerInputMap.StickDirectionMask(0.9f, 0));
        Assert.Equal(0, ControllerInputMap.StickDirectionMask(0, 0.2f));
    }

    [Fact]
    public void Controller_ports_do_not_mirror_player_two_while_player_one_is_connected_and_idle()
    {
        ResetPadState();
        PadState.SetEvdevConnected(0, true);
        PadState.SetEvdevConnected(1, true);
        PadState.SetButton(1, PadState.B, true);

        Assert.Equal(0, PadState.BitsForPort(0));
        Assert.Equal(1 << PadState.B, PadState.BitsForPort(1));
    }

    [Fact]
    public void Two_connected_gamepads_keep_independent_masks()
    {
        ResetPadState();
        PadState.SetGamePadConnected(0, true);
        PadState.SetGamePadConnected(1, true);
        PadState.ApplyMask(0, 1 << PadState.B);
        PadState.ApplyMask(1, 1 << PadState.Y);

        Assert.Equal(1 << PadState.B, PadState.BitsForPort(0));
        Assert.Equal(1 << PadState.Y, PadState.BitsForPort(1));
    }

    [Fact]
    public void Matching_active_api_snapshots_are_recognized_as_a_possible_mirror()
    {
        ResetPadState();
        PadState.SetGamePadConnected(0, true);
        PadState.SetGamePadConnected(1, true);
        PadState.SetGamePadPacketNumber(0, 7);
        PadState.SetGamePadPacketNumber(1, 7);
        PadState.ApplyMask(0, 1 << PadState.Down);
        PadState.ApplyMask(1, 1 << PadState.Down);

        Assert.True(PadState.GamePadPortsShareActiveInput());

        // Mirrored player slots can publish independent packet counters for one device.
        PadState.SetGamePadPacketNumber(1, 8);
        Assert.True(PadState.GamePadPortsShareActiveInput());
        PadState.SetGamePadPacketNumber(1, 7);

        PadState.ApplyMask(1, 1 << PadState.Up);
        Assert.False(PadState.GamePadPortsShareActiveInput());

        PadState.ApplyMask(0, 0);
        PadState.ApplyMask(1, 0);
        Assert.False(PadState.GamePadPortsShareActiveInput());
    }

    [Fact]
    public void Lone_player_two_can_be_promoted_to_player_one()
    {
        ResetPadState();
        PadState.SetEvdevConnected(1, true);
        PadState.SetButton(1, PadState.R3, true);

        Assert.Equal(1 << PadState.R3, PadState.BitsForPort(0));
        Assert.Equal(0, PadState.BitsForPort(1));
    }

    [Fact]
    public void Analog_direction_release_does_not_release_a_physical_dpad_button()
    {
        ResetPadState();
        PadState.SetButton(0, PadState.Up, true);
        PadState.SetAxisDirection(0, PadState.Up, true);
        PadState.SetAxisDirection(0, PadState.Up, false);

        Assert.True(PadState.IsDown(0, PadState.Up));
    }

    [Fact]
    public void Axis_direction_stays_held_until_the_hat_returns_to_center()
    {
        ResetPadState();
        PadState.SetEvdevConnected(0, true);
        PadState.SetAxisDirection(0, PadState.Down, true);
        PadState.LatchForCore();

        Assert.True(PadState.IsDown(0, PadState.Down));
        Assert.True((PadState.LatchedBits(0) & (1 << PadState.Down)) != 0);

        PadState.SetAxisDirection(0, PadState.Down, false);
        PadState.LatchForCore();
        Assert.False(PadState.IsDown(0, PadState.Down));
        Assert.Equal(0, PadState.LatchedBits(0) & (1 << PadState.Down));
    }

    [Fact]
    public void Dpad_button_remains_held_across_core_frames_until_release()
    {
        ResetPadState();
        PadState.SetEvdevConnected(0, true);
        PadState.SetButton(0, PadState.Down, true);

        for (var i = 0; i < 5; i++)
        {
            PadState.LatchForCore();
            Assert.Equal(1 << PadState.Down, PadState.LatchedBits(0));
        }

        PadState.SetButton(0, PadState.Down, false);
        PadState.LatchForCore();
        Assert.Equal(0, PadState.LatchedBits(0) & (1 << PadState.Down));
    }

    [Fact]
    public void Keyboard_direction_remains_held_across_core_frames_until_key_up()
    {
        ResetPadState();
        PadState.ApplyKey("Down", 40, true);

        for (var i = 0; i < 5; i++)
        {
            PadState.SustainHeldButtons();
            PadState.LatchForCore();
            Assert.Equal(1 << PadState.Down, PadState.LatchedBits(0));
        }

        PadState.ApplyKey("Down", 40, false);
        PadState.LatchForCore();
        Assert.Equal(0, PadState.LatchedBits(0) & (1 << PadState.Down));
    }

    [Theory]
    [InlineData("ButtonX", PadState.Y)]
    [InlineData("ButtonY", PadState.X)]
    public void Named_gamepad_face_buttons_follow_the_playstation_positions(string key, int expected)
    {
        ResetPadState();
        PadState.ApplyKey(key, 0, true);

        Assert.Equal(1 << expected, PadState.Bits);
    }

    [Fact]
    public void Samsung_gamepad_state_prevents_duplicate_evdev_face_button_but_keeps_remote_keys()
    {
        ResetPadState();
        PadState.SetGamePadConnected(0, true);
        PadState.SetEvdevConnected(0, true);
        PadState.ApplyMask(0, 1 << PadState.Down);
        PadState.SetButton(0, PadState.B, true); // duplicate evdev interpretation of the same D-pad press

        Assert.Equal(1 << PadState.Down, PadState.BitsForPort(0));

        PadState.ApplyKey("space", true);
        PadState.SustainHeldButtons();
        Assert.Equal((1 << PadState.Down) | (1 << PadState.B), PadState.BitsForPort(0));
        PadState.ApplyKey("space", false);
        Assert.Equal(1 << PadState.Down, PadState.BitsForPort(0));

        PadState.ClearGamePadPort(0);
        Assert.Equal(1 << PadState.B, PadState.BitsForPort(0));
    }

    [Fact]
    public void Evdev_input_survives_an_empty_snapshot_from_a_connected_samsung_gamepad()
    {
        ResetPadState();
        PadState.SetGamePadConnected(0, true);
        PadState.SetEvdevConnected(0, true);
        PadState.SetAxisDirection(0, PadState.Down, true);

        Assert.Equal(1 << PadState.Down, PadState.BitsForPort(0));
    }

    [Fact]
    public void Incomplete_linux_direction_source_does_not_lock_out_samsung_action()
    {
        ResetPadState();
        PadState.SetGamePadConnected(0, true);
        PadState.SetEvdevConnected(0, true);
        PadState.SetAxisDirection(0, PadState.Down, true);
        PadState.LatchForCore();
        Assert.Equal(1 << PadState.Down, PadState.LatchedBits(0));

        PadState.ApplyMask(0, 1 << PadState.A);
        PadState.LatchForCore();

        Assert.Equal((1 << PadState.Down) | (1 << PadState.A), PadState.LatchedBits(0));
        Assert.Contains("Mixed", PadState.InputCompactLine);
    }

    [Fact]
    public void Duplicate_keyboard_alias_events_keep_the_shared_button_held_until_all_aliases_release()
    {
        ResetPadState();
        PadState.ApplyKey("ButtonA", 0, true);
        PadState.ApplyKey("Return", 0, true);
        PadState.ApplyKey("Return", 0, true); // repeated down from the same event source
        PadState.ApplyKey("Return", 0, false);

        Assert.Equal(1 << PadState.B, PadState.BitsForPort(0));

        PadState.ApplyKey("ButtonA", 0, false);
        Assert.Equal(0, PadState.BitsForPort(0));
    }

    [Fact]
    public void Samsung_snapshot_suppresses_a_conflicting_evdev_face_alias_while_holding_down()
    {
        ResetPadState();
        PadState.SetGamePadConnected(0, true);
        PadState.SetEvdevConnected(0, true);
        PadState.ApplyMask(0, 1 << PadState.Down);
        PadState.SetAxisDirection(0, PadState.Down, true);
        PadState.SetButton(0, PadState.X, true); // alias reported only by the duplicate evdev interface

        for (var i = 0; i < 4; i++)
        {
            PadState.LatchForCore();
            Assert.Equal(1 << PadState.Down, PadState.LatchedBits(0));
        }

        PadState.SetAxisDirection(0, PadState.Down, false);
        PadState.SetButton(0, PadState.X, false);
        PadState.ApplyMask(0, 0);
        PadState.LatchForCore();
        Assert.Equal(0, PadState.LatchedBits(0));
    }

    [Fact]
    public void Samsung_snapshot_preserves_a_face_action_while_evdev_reports_held_down()
    {
        ResetPadState();
        PadState.SetGamePadConnected(0, true);
        PadState.SetEvdevConnected(0, true);
        PadState.ApplyMask(0, (1 << PadState.Down) | (1 << PadState.B));
        PadState.SetButton(0, PadState.Down, true);

        Assert.Equal((1 << PadState.Down) | (1 << PadState.B), PadState.BitsForPort(0));
    }

    [Fact]
    public void Face_button_is_not_filtered_without_a_second_source_to_confirm_the_direction()
    {
        ResetPadState();
        PadState.SetGamePadConnected(0, true);
        PadState.ApplyMask(0, (1 << PadState.Down) | (1 << PadState.B));

        Assert.Equal((1 << PadState.Down) | (1 << PadState.B), PadState.BitsForPort(0));
    }

    [Fact]
    public void Samsung_snapshot_keeps_movement_and_action_together_and_ignores_evdev_aliases()
    {
        ResetPadState();
        PadState.SetGamePadConnected(0, true);
        PadState.SetEvdevConnected(0, true);
        var simultaneous = (1 << PadState.Down) | (1 << PadState.A);
        PadState.ApplyMask(0, simultaneous);
        PadState.SetButton(0, PadState.Down, true);
        PadState.SetButton(0, PadState.X, true); // duplicate/incorrect evdev face event

        for (var i = 0; i < 5; i++)
        {
            PadState.LatchForCore();
            Assert.Equal(simultaneous, PadState.LatchedBits(0));
        }
    }

    [Fact]
    public void Guide_is_host_only_while_all_four_extended_PS_buttons_are_core_buttons()
    {
        ResetPadState();
        PadState.SetButton(0, PadState.L2, true);
        PadState.SetButton(0, PadState.R2, true);
        PadState.SetButton(0, PadState.L3, true);
        PadState.SetButton(0, PadState.R3, true);
        PadState.SetButton(0, PadState.Guide, true);
        PadState.LatchForCore();

        var buttons = PadState.LatchedBits(0);
        Assert.Equal(0xF000, buttons & 0xF000);
        Assert.NotEqual(0, buttons & (1 << PadState.Guide));
        Assert.Equal(0xF000, buttons & 0xFFFF);
        Assert.False(PadState.IsDown(0, PadState.Guide));
    }

    [Fact]
    public void Core_routes_one_controller_to_player_one_only()
    {
        ResetPadState();
        PadState.SetButton(0, PadState.Down, true);
        PadState.SetButton(1, PadState.Down, true);
        PadState.LatchForCore();

        Assert.Equal(1 << PadState.Down, PadState.LatchedBits(0));
        Assert.Equal(0, PadState.LatchedBits(1));
    }

    [Fact]
    public void Player_two_only_input_is_promoted_to_player_one()
    {
        ResetPadState();
        PadState.SetEvdevConnected(1, true);
        PadState.SetButton(1, PadState.B, true);
        PadState.LatchForCore();

        Assert.Equal(1 << PadState.B, PadState.LatchedBits(0));
        Assert.Equal(0, PadState.LatchedBits(1));
    }

    [Fact]
    public void Disconnect_clears_gamepad_buttons_and_stale_analog_axes()
    {
        ResetPadState();
        PadState.SetGamePadConnected(0, true);
        PadState.ApplyMask(0, (1 << PadState.B) | (1 << PadState.L3));
        PadState.SetAnalogLeft(0, 21000, -19000);

        PadState.ClearGamePadPort(0);

        Assert.Equal(0, PadState.BitsForPort(0));
        Assert.Equal((short)0, PadState.AnalogAxis(0, 0, 0));
        Assert.Equal((short)0, PadState.AnalogAxis(0, 0, 1));
    }

    [Fact]
    public void Samsung_source_stays_selected_through_100_press_release_cycles()
    {
        ResetPadState();
        PadState.SetGamePadConnected(0, true);
        PadState.SetEvdevConnected(0, true);
        var down = 1 << PadState.Down;
        var cross = 1 << PadState.B;
        PadState.ApplyMask(0, down);
        PadState.LatchForCore();
        Assert.Equal(down, PadState.LatchedBits(0));
        PadState.SetButton(0, PadState.X, true); // erroneous duplicate input
        for (var i = 0; i < 300; i++)
        {
            PadState.LatchForCore();
            Assert.Equal(down, PadState.LatchedBits(0));
        }
        for (var i = 0; i < 100; i++)
        {
            PadState.ApplyMask(0, down | cross);
            PadState.LatchForCore();
            Assert.Equal(down | cross, PadState.LatchedBits(0));
            PadState.ApplyMask(0, down);
            PadState.LatchForCore();
            Assert.Equal(down, PadState.LatchedBits(0));
        }
        PadState.ApplyMask(0, 0);
        PadState.LatchForCore();
        Assert.Equal(0, PadState.LatchedBits(0));
    }

    [Fact]
    public void Connected_sources_keep_a_stable_mixed_source_with_samsung_faces_and_linux_direction()
    {
        ResetPadState();
        PadState.SetGamePadConnected(0, true);
        PadState.SetEvdevConnected(0, true);
        PadState.SetAxisDirection(0, PadState.Down, true);
        PadState.LatchForCore();
        PadState.ApplyMask(0, 1 << PadState.X);
        PadState.SetButton(0, PadState.B, true);
        PadState.LatchForCore();
        Assert.Equal((1 << PadState.Down) | (1 << PadState.X), PadState.LatchedBits(0));
        PadState.SetAxisDirection(0, PadState.Down, false);
        PadState.SetButton(0, PadState.B, false);
        PadState.LatchForCore();
        Assert.Equal(1 << PadState.X, PadState.LatchedBits(0));
    }

    [Fact]
    public void Centering_stick_does_not_release_held_hat_or_vice_versa()
    {
        ResetPadState();
        PadState.SetEvdevConnected(0, true);
        PadState.SetAxisDirection(0, PadState.Down, true);
        PadState.SetStickDirection(0, PadState.Down, false);
        Assert.Equal(1 << PadState.Down, PadState.Bits);
        PadState.SetStickDirection(0, PadState.Down, true);
        PadState.SetAxisDirection(0, PadState.Down, false);
        Assert.Equal(1 << PadState.Down, PadState.Bits);
        PadState.SetStickDirection(0, PadState.Down, false);
        Assert.Equal(0, PadState.Bits);
    }

    [Fact]
    public void Ui_transition_preserves_held_linux_buttons_until_release()
    {
        ResetPadState();
        PadState.SetEvdevConnected(0, true);
        PadState.SetButton(0, PadState.Down, true);
        PadState.ClearTransientInput();
        PadState.LatchForCore();
        Assert.Equal(1 << PadState.Down, PadState.LatchedBits(0));
        PadState.SetButton(0, PadState.Down, false);
        PadState.LatchForCore();
        Assert.Equal(0, PadState.LatchedBits(0));
    }

    [Fact]
    public void Duplicate_keyboard_and_gamepad_events_for_one_button_produce_one_core_press()
    {
        ResetPadState();
        PadState.SetGamePadConnected(0, true);
        PadState.ApplyMask(0, 1 << PadState.B);
        PadState.ApplyKey("z", 90, true);
        PadState.LatchForCore();
        Assert.Equal(1 << PadState.B, PadState.LatchedBits(0));
        Assert.Equal(1, PadInputTelemetry.Read().CorePresses);

        PadState.ApplyMask(0, 0);
        PadState.LatchForCore();
        Assert.Equal(1 << PadState.B, PadState.LatchedBits(0));

        PadState.ApplyKey("z", 90, false);
        PadState.LatchForCore();
        Assert.Equal(0, PadState.LatchedBits(0));
        Assert.Equal(1, PadInputTelemetry.Read().CoreReleases);
    }

    [Fact]
    public void Connected_idle_player_one_does_not_receive_player_two_buttons_or_axes()
    {
        ResetPadState();
        PadState.SetEvdevConnected(0, true);
        PadState.SetEvdevConnected(1, true);
        PadState.SetButton(1, PadState.X, true);
        PadState.EvdevSetStickAxis(1, true, true, 24000);
        PadState.LatchForCore();
        Assert.Equal(0, PadState.LatchedBits(0));
        Assert.NotEqual(0, PadState.LatchedBits(1) & (1 << PadState.X));
        Assert.Equal((short)24000, PadState.AnalogAxis(1, 0, 0));
        Assert.Equal((short)24000, PadState.LatchedAnalogAxis(1, 0, 0));
    }

    private static void ResetPadState()
    {
        PadState.Clear();
        PadInputTelemetry.ResetForTests();
        PadState.SetGamePadConnected(0, false);
        PadState.SetGamePadConnected(1, false);
        PadState.SetEvdevConnected(0, false);
        PadState.SetEvdevConnected(1, false);
    }
}
