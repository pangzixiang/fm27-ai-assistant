import ssl
import unittest
from unittest.mock import Mock, patch

from windows import winpc


class WindowsMCPTests(unittest.TestCase):
    def setUp(self):
        self.enterContext(patch("windows.winpc.time.time", return_value=1800000000))
        self.pc = object.__new__(winpc.PC)

    def test_scope_and_expiry(self):
        for path, command in [
            (winpc.DASHBOARD, "shutdown"),
            (winpc.DASHBOARD, "power-check"),
            (winpc.HERMES, "exit 12-3"),
            (winpc.HERMES, "startup 12-3"),
            (winpc.DASHBOARD, "startup"),
            ("", "start"),
            (winpc.HERMES, "ps"),
            (winpc.HERMES, "status 1-2"),
            (winpc.DASHBOARD, "exit"),
            (winpc.DASHBOARD, "exit 2-4;start"),
            (winpc.DASHBOARD, "exit 012-3"),
        ]:
            with self.assertRaises(ValueError):
                winpc.parse_request(path, command + " 1800000010\n")
        for suffix in [
            "1799999999\n",
            "1800000040\n",
            "1800000001\nstart",
            "1800000001",
        ]:
            with self.assertRaises(ValueError):
                winpc.parse_request(winpc.DASHBOARD, "start " + suffix)
        self.assertEqual(
            winpc.parse_request(winpc.DASHBOARD, "exit 123-456 1800000015\n"),
            ("exit", 1800000015, "123-456"),
        )
        self.assertEqual(
            winpc.parse_request(winpc.HERMES, "power-check 1800000015\n"),
            ("power-check", 1800000015, ""),
        )

    def test_power_check_is_not_shutdown(self):
        self.pc.ps = Mock(return_value="ready")
        self.assertEqual(self.pc.game("power-check", 1800000015), "ready")
        self.assertIn("-Action power-check ", self.pc.ps.call_args.args[0])
        self.assertNotIn("shutdown", self.pc.ps.call_args.args[0])
        with self.assertRaises(ValueError):
            self.pc.game("shutdown", 1799999999)
        self.pc.ps.assert_called_once()

    def test_startup_requires_a_process_and_only_returns_diagnostic_codes(self):
        args = winpc.parse_request(winpc.DASHBOARD, "startup 12-34 1800000010\n")
        self.pc.ps = Mock(return_value="unsupported-27314995")
        with self.assertRaises(ValueError):
            self.pc.game("startup", 1800000010, "12-3;exit")
        self.pc.ps.assert_not_called()
        self.assertEqual(self.pc.game(*args), "unsupported-27314995")
        self.assertIn(
            "-Action startup -Expires 1800000010 -Target 12-34;",
            self.pc.ps.call_args.args[0],
        )
        for bad in [
            "sent",
            "unsupported-0",
            "unsupported-latest",
            "unsupported-12345678901",
        ]:
            self.pc.ps.return_value = bad
            with self.assertRaises(RuntimeError):
                self.pc.game(*args)

    def test_exit_target_validated_before_shell(self):
        self.pc.ps = Mock(return_value="sent")
        for target in ["", "0-1", "5-6;7", "1-2\n"]:
            with self.assertRaises(ValueError):
                self.pc.game("exit", 1800000010, target)
        self.pc.ps.assert_not_called()
        self.assertEqual(self.pc.game("exit", 1800000010, "12-34"), "sent")
        self.assertIn("-Target 12-34;", self.pc.ps.call_args.args[0])

    def test_bad_shell_status_and_no_replay(self):
        self.pc.call = Mock(return_value=[{"text": "Response: sent\nStatus Code: 1"}])
        with self.assertRaises(RuntimeError):
            self.pc.game("start", 1800000010)
        self.pc.call.assert_called_once()
        self.pc.call.side_effect = TimeoutError
        with self.assertRaises(TimeoutError):
            self.pc.game("start", 1800000010)
        self.assertEqual(self.pc.call.call_count, 2)

    @patch("windows.winpc.socket.create_connection")
    def test_name_and_certificate_required_after_dhcp_change(self, connect):
        tls = Mock()
        for addr in ("192.168.3.4", "192.168.3.6"):
            client = winpc.DesktopConnection(addr, tls)
            client.connect()
            connect.assert_called_with((addr, winpc.PORT), timeout=5)
            tls.wrap_socket.assert_called_with(
                connect.return_value, server_hostname="shawn"
            )
        tls.wrap_socket.side_effect = ssl.SSLCertVerificationError()
        with self.assertRaises(ssl.SSLCertVerificationError):
            client.connect()
        connect.return_value.close.assert_called_once()

    @patch("windows.winpc.platform.release", return_value="WSL2-microsoft")
    @patch("windows.winpc.subprocess.check_output")
    def test_resolve_again_each_time_and_fail_closed(self, lookup, _):
        lookup.side_effect = [
            "192.168.1.5\r\n",
            "192.168.1.99\r\n",
            "198.18.0.77",
            "8.8.8.8",
            "",
            "192.168.1.5 192.168.1.9",
        ]
        self.assertEqual(winpc.resolve(), "192.168.1.5")
        self.assertEqual(winpc.resolve(), "192.168.1.99")
        for _ in range(4):
            with self.assertRaises(RuntimeError):
                winpc.resolve()

    def test_stateless_rpc_errors_do_not_fall_through(self):
        self.pc.conn = Mock()
        self.pc.seq = 0
        self.pc.token = "example"
        reply = self.pc.conn.getresponse.return_value
        reply.getheader.return_value = None
        reply.headers.get_content_type.return_value = "text/event-stream"
        for i, status in enumerate([301, 401, 200, 200, 200], 1):
            reply.status = status
            reply.read.return_value = b'data: {"jsonrpc":"2.0","id":0,"result":{}}\n\n'
            with self.assertRaises(RuntimeError):
                self.pc.rpc("tools/call", {})
            self.assertEqual(self.pc.conn.request.call_count, i)
        reply.read.return_value = (
            b'data: {"jsonrpc":"2.0","id":6,"result":{"ok":true}}\n\n'
        )
        self.assertEqual(self.pc.rpc("tools/call", {}), {"ok": True})
