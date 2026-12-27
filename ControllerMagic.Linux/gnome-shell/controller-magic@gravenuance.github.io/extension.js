// On Wayland only the desktop knows the window in front and the cursor's place. This passes on the little
// Controller Magic needs of that, to the installed Controller Magic alone. ShellExtension.cs is the other end.
import Clutter from 'gi://Clutter';
import Gio from 'gi://Gio';
import GLib from 'gi://GLib';
import Meta from 'gi://Meta';

import {Extension} from 'resource:///org/gnome/shell/extensions/extension.js';
import * as Main from 'resource:///org/gnome/shell/ui/main.js';

const APP_NAME = 'io.github.gravenuance.ControllerMagic';
const APP_PROGRAM = '/usr/lib/controller-magic/controller-magic';
const OBJECT_PATH = '/io/github/gravenuance/ControllerMagic';
const INTERFACE_NAME = 'io.github.gravenuance.ControllerMagic.Shell';
const INTERFACE = `
<node>
  <interface name="${INTERFACE_NAME}">
    <signal name="Focus">
      <arg name="window" type="t"/>
      <arg name="process" type="u"/>
      <arg name="isApp" type="b"/>
      <arg name="monitor" type="i"/>
      <arg name="fullscreen" type="b"/>
      <arg name="title" type="s"/>
      <arg name="windowClass" type="s"/>
    </signal>
    <method name="Cursor">
      <arg name="monitor" type="i" direction="out"/>
      <arg name="connector" type="s" direction="out"/>
      <arg name="onTaskbar" type="b" direction="out"/>
    </method>
    <method name="Windows">
      <arg name="windowsAndMinimized" type="a(tb)" direction="out"/>
    </method>
    <method name="MoveToMonitor">
      <arg name="window" type="t" direction="in"/>
      <arg name="monitor" type="i" direction="in"/>
    </method>
  </interface>
</node>`;

const NO_WINDOW = [0, 0, false, -1, false, '', ''];

export default class ControllerMagicExtension extends Extension {
    enable() {
        this._object = Gio.DBusExportedObject.wrapJSObject(INTERFACE, this);
        this._object.export(Gio.DBus.session, OBJECT_PATH);
        this._nameWatch = Gio.DBus.session.watch_name(APP_NAME, Gio.BusNameWatcherFlags.NONE,
            (_bus, _name, owner) => this._checkApp(owner), () => this._forgetApp());
    }

    disable() {
        if (this._app)
            this._sendFocus(NO_WINDOW);
        this._forgetApp();
        Gio.DBus.session.unwatch_name(this._nameWatch);
        this._nameWatch = null;
        this._object.unexport();
        this._object = null;
    }

    // Any program can take the app's name on the bus, so its program file has to be the installed one too.
    _checkApp(owner) {
        this._forgetApp();
        this._check = new Gio.Cancellable();
        Gio.DBus.session.call('org.freedesktop.DBus', '/org/freedesktop/DBus', 'org.freedesktop.DBus',
            'GetConnectionUnixProcessID', new GLib.Variant('(s)', [owner]), new GLib.VariantType('(u)'),
            Gio.DBusCallFlags.NONE, -1, this._check, (bus, result) => {
                try {
                    const [pid] = bus.call_finish(result).deepUnpack();
                    // Still the same program when an update has replaced the file.
                    const program = GLib.file_read_link(`/proc/${pid}/exe`).replace(/ \(deleted\)$/, '');
                    if (program === APP_PROGRAM)
                        this._serve(owner);
                    else
                        console.warn(`${this.uuid}: not answering ${program}`);
                } catch (e) {
                    if (!e.matches?.(Gio.IOErrorEnum, Gio.IOErrorEnum.CANCELLED))
                        console.warn(`${this.uuid}: couldn't check who is asking: ${e.message}`);
                }
            });
    }

    _serve(owner) {
        this._app = owner;
        global.display.connectObject('notify::focus-window', () => this._followFocus(), this);
        // Over a fullscreen window the overview is what the user is looking at.
        Main.overview.connectObject('showing', () => this._report(), 'hidden', () => this._report(), this);
        this._followFocus();
    }

    _forgetApp() {
        this._check?.cancel();
        this._check = null;
        this._app = null;
        this._window?.disconnectObject(this);
        this._window = null;
        global.display.disconnectObject(this);
        Main.overview.disconnectObject(this);
    }

    _followFocus() {
        this._window?.disconnectObject(this);
        this._window = global.display.focus_window;
        this._window?.connectObject(
            'notify::fullscreen', () => this._report(),
            'notify::title', () => this._report(),
            'unmanaged', () => (this._window = null), this);
        this._report();
    }

    _report() {
        const window = this._window;
        if (!window) {
            this._sendFocus(NO_WINDOW);
            return;
        }

        const fullscreen = window.is_fullscreen() && !Main.overview.visible;
        this._sendFocus([
            window.get_id(), Math.max(window.get_pid(), 0), isApp(window), window.get_monitor(), fullscreen,
            // Only looked at in a fullscreen window.
            fullscreen ? window.get_title() ?? '' : '',
            fullscreen ? window.get_wm_class() ?? '' : '',
        ]);
    }

    // To the app alone, as other programs can listen for a signal without an address.
    _sendFocus(focus) {
        Gio.DBus.session.emit_signal(this._app, OBJECT_PATH, INTERFACE_NAME, 'Focus',
            new GLib.Variant('(tubibss)', focus));
    }

    CursorAsync(_parameters, invocation) {
        this._answer(invocation, '(isb)', () => {
            const monitor = global.display.get_current_monitor();
            return [monitor, connectorOf(monitor), isTaskbarUnderCursor()];
        });
    }

    WindowsAsync(_parameters, invocation) {
        this._answer(invocation, '(a(tb))', () =>
            [global.display.list_all_windows().filter(isApp).map(window => [window.get_id(), window.minimized])]);
    }

    MoveToMonitorAsync([id, monitor], invocation) {
        this._answer(invocation, '()', () => {
            const window = global.display.list_all_windows().find(candidate => candidate.get_id() === id);
            if (window && monitor >= 0 && monitor < global.display.get_n_monitors())
                window.move_to_monitor(monitor);
            return [];
        });
    }

    _answer(invocation, type, action) {
        if (invocation.get_sender() === this._app)
            invocation.return_value(new GLib.Variant(type, action()));
        else
            invocation.return_error_literal(Gio.DBusError, Gio.DBusError.ACCESS_DENIED, 'Only for Controller Magic');
    }
}

// A window of its own, not a dialog that belongs to one.
function isApp(window) {
    return window.window_type === Meta.WindowType.NORMAL && !window.skip_taskbar && !window.get_transient_for();
}

// The name X11 apps know a screen by; their coordinates can differ from the desktop's.
function connectorOf(monitor) {
    return global.backend.get_monitor_manager().get_logical_monitors()
        .find(candidate => candidate.get_number() === monitor)?.get_monitors()[0]?.get_connector() ?? '';
}

// The top bar, the dock (Ubuntu's or the overview's), or a menu or window preview opened from one.
function isTaskbarUnderCursor() {
    const [x, y] = global.get_pointer();
    let actor = global.stage.get_actor_at_pos(Clutter.PickMode.REACTIVE, x, y);
    while (actor) {
        if (actor === Main.panel || actor === Main.overview.dash || actor.name === 'dashtodockContainer')
            return true;
        // A menu hangs elsewhere on the stage, but knows what it was opened from.
        actor = actor._sourceActor ?? actor.get_parent();
    }
    return false;
}
