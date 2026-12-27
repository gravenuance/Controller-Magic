import unittest
from unittest import mock

import package


class LeftBehind(unittest.TestCase):
    def left_behind(self, *new: str) -> list[str]:
        with mock.patch.object(package, "system_files", return_value={"/etc/passwd", *new}):
            return package.left_behind({"/etc/passwd"})

    def test_what_another_program_wrote_to_var_does_not_count(self) -> None:
        self.assertEqual([], self.left_behind("/var/lib/waagent/events/1.tld", "/var/cache/man/index.db"))

    def test_the_apps_own_files_in_var_count(self) -> None:
        ours = ["/var/cache/controller-magic", "/var/lib/ControllerMagic/state"]
        self.assertEqual(ours, self.left_behind(*ours))

    def test_anything_new_in_etc_or_usr_counts(self) -> None:
        self.assertEqual(["/etc/udev/rules.d/1.rules", "/usr/lib/x"], self.left_behind("/usr/lib/x", "/etc/udev/rules.d/1.rules"))


if __name__ == "__main__":
    unittest.main()
