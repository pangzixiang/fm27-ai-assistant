import os
import unittest
import uuid
from pathlib import Path
from unittest.mock import Mock, patch

import game
from dispatch_proof import Blocked
from windows import winpc

if os.environ.get("FM27_TEST_DISPATCH") == "1":
    import screen

TARGET = "1234567890-1234567890123456789"


class ScreenRelayTests(unittest.TestCase):
    @patch("windows.winpc.time.time", return_value=1800000000)
    def test_only_dashboard_and_exact_process(self, now):
        pc = object.__new__(winpc.PC)
        pc.ps = Mock(return_value="waiting3")
        for action in winpc.SCREEN:
            line = f"{action} {TARGET} 1800000012\n"
            self.assertLess(len(line), 64)
            self.assertEqual(
                winpc.parse_request(winpc.DASHBOARD, line), (action, 1800000012, TARGET)
            )
            with self.assertRaises(ValueError):
                winpc.parse_request(winpc.HERMES, line)
        for action in (
            "screen-auto2",
            "screen-auto0",
            "screen-ps",
            "screen-black;exit",
        ):
            with self.assertRaises(ValueError):
                winpc.parse_request(winpc.DASHBOARD, f"{action} {TARGET} 1800000012\n")
            with self.assertRaises(ValueError):
                pc.game(action, 1800000012, TARGET)
        for bad in ("", TARGET + ";exit", "1-01"):
            with self.assertRaises(ValueError):
                pc.game("screen-black", 1800000012, bad)
        with self.assertRaises(ValueError):
            pc.game("screen-black", 1799999999, TARGET)
        pc.ps.assert_not_called()
        self.assertEqual(pc.game("screen-auto3", 1800000012, TARGET), "waiting3")
        self.assertIn("::Request('auto3'", pc.ps.call_args.args[0])
        pc.ps.return_value = "sent"
        with self.assertRaises(RuntimeError):
            pc.game("screen-wake", 1800000012, TARGET)
        self.assertEqual(pc.ps.call_count, 2)


@unittest.skipUnless(os.environ.get("FM27_TEST_DISPATCH") == "1", "requires PostgreSQL")
class ScreenTests(unittest.TestCase):
    def setUp(self):

        import psycopg
        from psycopg.rows import dict_row

        self.c = psycopg.connect(autocommit=True, row_factory=dict_row)
        self.addCleanup(self.c.close)
        self.enterContext(self.c.transaction(force_rollback=True))
        schema = "screen_" + uuid.uuid4().hex
        self.sql("CREATE SCHEMA " + schema)
        self.sql("SET LOCAL search_path = " + schema)
        ddl = Path(__file__).with_name("dispatch.sql").read_text()
        self.sql(ddl)
        self.sql("UPDATE game_control SET instance=%s,seen_at=now()", (TARGET,))
        self.sql("""INSERT INTO dispatch_jobs (request_id, source_seq,branch,day,club,save_stamp,last_match,phase,reason)
            VALUES ('test',1,'test',current_date,'t','a','b','queued','c')""")
        self.sql(ddl)
        self.remote = self.enterContext(patch.object(game, "remote"))

    def sql(self, *args):
        return self.c.execute(*args)

    def state(self):
        return self.sql(screen.STATE).fetchone()

    def start(self):
        self.sql("UPDATE dispatch_control SET enabled=true")
        self.sql("UPDATE dispatch_jobs SET phase='running', admission_id='qa'")
        self.remote.side_effect = [TARGET, "waiting3"]
        screen.tick(self.c)
        self.remote.assert_called_with("screen-auto3", TARGET)
        self.assertEqual(self.state()["auto_instance"], TARGET)
        self.remote.reset_mock(side_effect=True)

    def press(self, age=0):
        self.sql(
            """UPDATE screen_control SET action='black',target=%s,
            requested_at=now()-make_interval(secs=>%s)""",
            (TARGET, age),
        )

    def test_idle_or_queued_never_arms_and_refresh_never_wakes(self):
        self.assertEqual(self.state()["minutes"], 3)
        self.sql("UPDATE dispatch_control SET enabled=true")
        screen.tick(self.c)
        self.sql("UPDATE dispatch_jobs SET phase='running'")
        screen.tick(self.c)
        self.remote.assert_not_called()
        self.remote.return_value = "black0"
        screen.tick(self.c, True)
        screen.tick(self.c, True)
        self.remote.assert_called_once_with("screen-status", TARGET)
        self.assertEqual(self.state()["state"], "black0")

    def test_new_delay_renewal_and_disable(self):
        self.start()
        screen.tick(self.c)
        self.remote.assert_not_called()
        self.sql("UPDATE screen_control SET minutes=10,renewed_at=NULL")
        self.remote.return_value = "black10"
        screen.tick(self.c)
        self.remote.assert_called_once_with("screen-auto10", TARGET)
        self.sql("UPDATE screen_control SET minutes=0")
        self.remote.return_value = "normal"
        screen.tick(self.c)
        self.remote.assert_called_with("screen-stop", TARGET)
        self.assertIsNone(self.state()["auto_instance"])
        screen.tick(self.c)
        self.assertEqual(self.remote.call_count, 2)

    def test_fault_keeps_cover_and_a_clean_pause_stops_it(self):
        self.start()
        self.sql("UPDATE dispatch_control SET enabled=false")
        self.sql("UPDATE dispatch_jobs SET phase='blocked'")
        self.sql("UPDATE screen_control SET renewed_at=NULL")
        self.remote.return_value = "black3"
        screen.tick(self.c)
        self.remote.assert_called_once_with("screen-auto3", TARGET)
        self.sql("UPDATE dispatch_jobs SET phase='queued'")
        self.remote.return_value = "normal"
        screen.tick(self.c)
        self.remote.assert_called_with("screen-stop", TARGET)

    def test_never_rebind_old_admission_to_restarted_game(self):
        self.start()
        self.remote.return_value = "changed"
        self.sql("UPDATE screen_control SET renewed_at=NULL")
        screen.tick(self.c)
        self.assertIsNone(self.state()["auto_instance"])
        self.sql("UPDATE game_control SET instance='12-12'")
        screen.tick(self.c)
        self.remote.assert_called_once_with("screen-auto3", TARGET)

    def test_ambiguous_button_is_not_replayed(self):
        self.press()
        self.remote.side_effect = Blocked("timeout")
        screen.tick(self.c)
        screen.tick(self.c)
        self.remote.assert_called_once_with("screen-black", TARGET)
        self.assertIsNone(self.state()["action"])
        self.assertIn("待核对", self.state()["reason"])

    def test_fresh_button_only_for_same_idle_instance(self):
        self.press(24)
        screen.tick(self.c)
        self.press()
        self.sql("UPDATE game_control SET instance='12-12'")
        screen.tick(self.c)
        self.press()
        self.sql(
            "UPDATE game_control SET instance=%s,action='exit',phase='queued'",
            (TARGET,),
        )
        screen.tick(self.c)
        self.remote.assert_not_called()
        self.press()
        self.sql("UPDATE game_control SET action=NULL,phase='idle'")
        self.remote.return_value = "black0"
        screen.tick(self.c)
        self.assertEqual(self.state()["state"], "black0")
        self.remote.assert_called_once_with("screen-black", TARGET)
        self.assertEqual(
            self.sql("SELECT phase FROM dispatch_jobs").fetchone()["phase"], "queued"
        )
