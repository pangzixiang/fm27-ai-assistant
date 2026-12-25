import socket
import unittest
from unittest.mock import patch

from live.settings import render
from live.lease import watch
from windows import winpc


class ViewingTests(unittest.TestCase):
    def setUp(self):
        self.enterContext(patch("windows.winpc.time.time", return_value=1800000000))
        self.pc = self.enterContext(patch("windows.winpc.PC"))
        self.ps = self.pc.return_value.__enter__.return_value.ps
        self.ps.return_value = "ok"
        self.command = "hd 23-45 " + "ab" * 16 + " 1800000015\n"

    def test_media_has_its_own_socket(self):
        for wrong in (winpc.HERMES, winpc.DASHBOARD, "live"):
            with self.assertRaises(ValueError):
                winpc.live_request(wrong, self.command)
        with self.assertRaises(ValueError):
            winpc.parse_request(winpc.LIVE, "start 1800000010\n")
        self.pc.assert_not_called()

    def test_bad_input_never_reaches_windows(self):
        for old, new in (
            ("hd", "4k"), ("hd", "smooth 120"), ("hd", "start"), ("hd", "screen-black"), ("hd", "shutdown"),
            ("23-45", "23-0"), ("23-45", "23-45'"), ("ab", "gg"),
            ("1800000015", "1799999999"), ("1800000015", "1800000099"),
            ("\n", "\nextra"),
        ):
            with self.assertRaises(ValueError):
                winpc.live_request(winpc.LIVE, self.command.replace(old, new))
        self.pc.assert_not_called()

    def test_limited_control(self):
        for action in ("hd", "low", "full", "smooth", "keep", "stop", "check"):
            self.assertEqual(winpc.live_request(winpc.LIVE, self.command.replace("hd", action)), "ok")
            self.assertIn(f"[FmLive]::Request('{action}','23-45'", self.ps.call_args.args[0])
        self.ps.return_value = "arbitrary"
        with self.assertRaises(RuntimeError):
            winpc.live_request(winpc.LIVE, self.command)

    def test_missing_frames_only_at_startup(self):
        self.ps.return_value = "no-frames"
        for action in ("hd", "low", "full", "smooth"):
            self.assertEqual(winpc.live_request(winpc.LIVE, self.command.replace("hd", action)), "no-frames")
        for action in ("keep", "stop", "check"):
            with self.assertRaises(RuntimeError):
                winpc.live_request(winpc.LIVE, self.command.replace("hd", action))

    def test_desktop_reasons_are_preflight_only(self):
        for status in ("locked", "desktop", "minimized", "background"):
            self.ps.return_value = status
            request = self.command.replace("hd", "check")
            self.assertEqual(winpc.live_request(winpc.LIVE, request), status)
            with self.assertRaises(RuntimeError):
                winpc.live_request(winpc.LIVE, self.command)

    def test_private_config(self):
        for bad in ("0.0.0.0", "127.0.0.1", "192.168.1.1\n", "8.8.8.8"):
            with self.assertRaises(ValueError):
                render(bad, "192.168.1.2", "a"*40)
        with self.assertRaises(ValueError):
            render("192.168.1.1", "192.168.1.2", "")
        text = render("192.168.1.1", "192.168.1.2", "a"*40)
        self.assertIn('ips: [192.168.1.2]', text)
        self.assertIn('record: false', text)
        self.assertIn('^fm_[0-9a-f]{32}$', text)

    def test_relay_closes_on_eof_timeout_or_invalid_input(self):
        for data in (b"++", b"x", None):
            a, b = socket.socketpair()
            with a, b:
                if data is not None:
                    a.sendall(data)
                    a.shutdown(socket.SHUT_WR)
                watch(b, timeout=0.02)
                self.assertEqual(a.recv(1), b"1")
