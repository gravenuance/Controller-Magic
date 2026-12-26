"""Stands in for the part of a desktop that shows tray icons: it takes the icons' registrations on the
session bus and lists those whose app still runs. pad_drives_desktop.py starts it."""
import dbus
import dbus.service
from dbus.mainloop.glib import DBusGMainLoop
from gi.repository import GLib

NAME = "org.kde.StatusNotifierWatcher"


class Watcher(dbus.service.Object):
    def __init__(self, bus: dbus.Bus) -> None:
        super().__init__(bus, "/StatusNotifierWatcher")
        self.items: list[str] = []
        bus.add_signal_receiver(self.owner_changed, "NameOwnerChanged", "org.freedesktop.DBus")

    def owner_changed(self, name: str, _old: str, new: str) -> None:
        if not new and name in self.items:
            self.items.remove(name)

    @dbus.service.method(NAME, in_signature="s")
    def RegisterStatusNotifierItem(self, service: str) -> None:
        self.items.append(str(service))

    @dbus.service.method(NAME, in_signature="s")
    def RegisterStatusNotifierHost(self, service: str) -> None:
        pass

    @dbus.service.method(dbus.PROPERTIES_IFACE, in_signature="ss", out_signature="v")
    def Get(self, _interface: str, name: str) -> object:
        return self.GetAll(_interface)[name]

    @dbus.service.method(dbus.PROPERTIES_IFACE, in_signature="s", out_signature="a{sv}")
    def GetAll(self, _interface: str) -> dict[str, object]:
        return {"RegisteredStatusNotifierItems": dbus.Array(self.items, signature="s"),
                "IsStatusNotifierHostRegistered": True, "ProtocolVersion": 0}


DBusGMainLoop(set_as_default=True)
session = dbus.SessionBus()
watcher = Watcher(session)
name = dbus.service.BusName(NAME, session)
GLib.MainLoop().run()
