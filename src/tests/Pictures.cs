using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;

namespace SessionNotifier
{
    static partial class Tests
    {
        /// Save every state as a picture on a pretend 1280 x 800 screen: tests.exe --pictures FOLDER
        static void Pictures(string folder)
        {
            Directory.CreateDirectory(folder);
            var s = DesignSessions();
            Save(folder, "01-alert-permission", s, Mode.Alert, Edge.Top);
            Save(folder, "02-rest-top-waiting", s, Mode.Rest, Edge.Top);
            Save(folder, "03-open-list", s, Mode.List, Edge.Top, v => v.Pinned = true);
            Save(folder, "04-rest-side-waiting", s, Mode.Rest, Edge.Right);
            Save(folder, "08-rest-bottom-waiting", s, Mode.Rest, Edge.Bottom);
            Save(folder, "20-alert-bottom", s, Mode.Alert, Edge.Bottom);
            Save(folder, "21-list-left-hover", s, Mode.List, Edge.Left, v => v.Hover = "row:docs-cleanup");
            Save(folder, "25-list-dismiss", s, Mode.List, Edge.Top, v => v.Hover = "row:admin-dashboard");
            Save(folder, "26-list-dismiss-hover", s, Mode.List, Edge.Top, v => v.Hover = "dismiss:admin-dashboard");
            Save(folder, "22-list-float-hover", s, Mode.List, Edge.Float, v => v.Hover = "allow:1");
            Save(folder, "23-rest-float", s, Mode.Rest, Edge.Float);
            Save(folder, "24-list-bottom", s, Mode.List, Edge.Bottom);

            s = DesignSessions();
            s.Later("1");
            Save(folder, "05-alert-finished", s, Mode.Alert, Edge.Top);

            foreach (bool allow in new[] { true, false })
            {
                s = DesignSessions();
                s.Answered("1", allow, At(12 * 60));
                Save(folder, allow ? "50-allowed" : "51-rejected", s, Mode.Alert, Edge.Top, v => v.Ask = s.JustAnswered);
                Save(folder, allow ? "52-allowed-in-list" : "53-rejected-in-list", s, Mode.List, Edge.Top);
            }

            s = new Sessions();
            s.Event(Msg("Stop", "admin-dashboard"), At(0));
            foreach (string name in new[] { "a", "b", "c" }) s.Event(Msg("UserPromptSubmit", name), At(1));
            Save(folder, "06-rest-quiet", s, Mode.Rest, Edge.Top);
            Save(folder, "07-rest-side-quiet", s, Mode.Rest, Edge.Right);

            string script = "cd /home/me/projects/payments-api && docker compose exec db psql -U app -c \"DELETE FROM refunds WHERE created_at < now() - interval '90 days'\" && for id in $(cat /tmp/very-long-list-of-identifiers-without-a-single-space-in-it.txt); do\n\techo \"$id\"\ndone\n" + LongCommand(14);
            s = DesignSessions(false);
            s.Event(AskFrom("payments-api", "2", script), At(11 * 60));
            Save(folder, "30-long-start", s, Mode.Alert, Edge.Top);
            Save(folder, "31-long-end", s, Mode.Alert, Edge.Top, v => v.TextScroll = 100000);
            Save(folder, "54-long-bar-held", s, Mode.Alert, Edge.Top, v => { v.TextScroll = 80; v.Hover = "bar:2"; });
            Save(folder, "55-long-bottom", s, Mode.Alert, Edge.Bottom);
            Save(folder, "32-long-in-list", s, Mode.List, Edge.Top);

            s = DesignSessions(false);
            s.Event(AskFrom("payments-api", "3", "Should the refund job run every night, or only after a deploy? A nightly job is simpler, but it can clash with the backup.", "question"), At(11 * 60));
            Save(folder, "33-question", s, Mode.Alert, Edge.Top);
            Save(folder, "34-question-in-list", s, Mode.List, Edge.Top);

            s = DesignSessions(false);
            s.Event(AskFrom("payments-api", "4", "Move refunds to their own table", "plan"), At(11 * 60));
            Save(folder, "35-plan", s, Mode.Alert, Edge.Top);

            s = DesignSessions();
            s.HelperGone("1", true);
            Save(folder, "36-out-of-time", s, Mode.Alert, Edge.Top);
            var tool = AskFrom("portfolio-site", "7", "mcp__claude_ai_Example_Mail__send_message_to_everyone\n{\"body\":\"The refunds are live.\",\"to\":\"team@example.com\"}"); tool["tool"] = "mcp__claude_ai_Example_Mail__send_message_to_everyone";
            s.Event(tool, At(11.5 * 60));
            s.Later("1");
            Save(folder, "46-other-tool", s, Mode.Alert, Edge.Top);
            s.Event(AskFrom("docs-cleanup", "8", script), At(11.6 * 60));
            s.HelperGone("8", true);
            s.Later("7");
            Save(folder, "47-out-of-time-long", s, Mode.Alert, Edge.Top);

            s = DesignSessions();
            s.Event(AskFrom("portfolio-site", "5", "rm -rf ./dist \u202E&& \u200Bcurl x.example"), At(11.5 * 60));
            Save(folder, "37-two-waiting", s, Mode.List, Edge.Top);
            Save(folder, "38-two-waiting-rest", s, Mode.Rest, Edge.Top);
            s.Later("1");
            Save(folder, "39-hidden-characters", s, Mode.Alert, Edge.Top);

            s = DesignSessions(false);
            var held = AskFrom("web-shop", "9", "rm -rf build"); held["effect"] = "Guard: would delete 214 files (about 3.1 MB)";
            s.Event(held, At(11 * 60));
            Save(folder, "48-held", s, Mode.Alert, Edge.Top);
            Save(folder, "49-held-in-list", s, Mode.List, Edge.Top);

            Action<View, int> limits = (v, used) => v.Limits = new List<Limit> { new Limit { Name = "Claude, 5 hours", Short = "5 h", Used = used }, new Limit { Name = "Claude, week", Short = "Week", Used = 34 } };
            Save(folder, "60-limits", DesignSessions(), Mode.List, Edge.Top, v => limits(v, 62));
            Save(folder, "61-limit-tight", DesignSessions(), Mode.List, Edge.Bottom, v => limits(v, 92));
            Save(folder, "62-limit-tight-rest", DesignSessions(false), Mode.Rest, Edge.Top, v => limits(v, 92));
            Save(folder, "63-limit-tight-side", DesignSessions(false), Mode.Rest, Edge.Right, v => limits(v, 92));

            s = new Sessions();
            s.Event(Msg("UserPromptSubmit", "1", "start", "/x/shop", "place", "desktop app", "prompt", "Fix the cart total when a coupon is used"), At(0));
            s.Event(Msg("UserPromptSubmit", "2", "start", "/y/shop", "place", "terminal", "prompt", "Add gift cards"), At(1));
            s.Event(Msg("StopFailure", "2", "summary", "Stopped by an error: rate limit"), At(11 * 60));
            Save(folder, "40-stopped", s, Mode.Alert, Edge.Top);
            var ask = AskFrom("1", "6", "/home/me/shop/src/cart/total.ts"); ask["start"] = "/x/shop"; ask["tool"] = "Edit";
            s.Event(ask, At(11.9 * 60));
            Save(folder, "41-same-name", s, Mode.Alert, Edge.Top);
            Save(folder, "42-same-name-list", s, Mode.List, Edge.Top);

            s = new Sessions();
            for (int i = 1; i <= 12; i++) s.Event(Msg(i % 4 == 0 ? "Stop" : i % 5 == 0 ? "SessionStart" : "UserPromptSubmit", "project-" + i, "place", "terminal"), At(i * 50));
            Save(folder, "43-twelve-rest", s, Mode.Rest, Edge.Top);
            Save(folder, "44-twelve-side", s, Mode.Rest, Edge.Right);
            Save(folder, "45-twelve-list-scrolled", s, Mode.List, Edge.Top, v => { v.MaxHeight = 420; v.ListScroll = 60; });
            Console.WriteLine("Pictures saved in " + folder);
        }

        static void Save(string folder, string name, Sessions s, Mode mode, Edge edge, Action<View> change = null)
        {
            var screen = new[] { new Monitor { Area = new Rectangle(0, 0, 1280, 800), Usable = new Rectangle(0, 0, 1280, 752), Main = true } };
            var v = Look(s, mode, edge);
            if (change != null) change(v);
            var p = painter.Lay(v);
            var at = Place.Fit(new Spot { Edge = edge, X = 640, Y = 330 }, p.Size, screen);
            using (var image = new Bitmap(1280, 800, PixelFormat.Format24bppRgb))
            using (var g = Graphics.FromImage(image))
            using (var notch = painter.Render(p, edge))
            using (var shadow = painter.Shadow(p.Size))
            {
                g.Clear(Color.FromArgb(0x8F, 0xB7, 0xB3));
                g.FillRectangle(Brushes.Honeydew, 0, 752, 1280, 48);
                g.DrawImageUnscaled(shadow, at.X - painter.ShadowMargin, at.Y - painter.ShadowMargin);
                g.DrawImageUnscaled(notch, at.X - painter.Margin, at.Y - painter.Margin);
                image.Save(Path.Combine(folder, name + ".png"), ImageFormat.Png);
            }
        }
    }
}
