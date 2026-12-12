using System.Collections.Generic;

namespace Characters.InputHandling
{
    /// <summary>
    /// Default command set. All directions are relative to facing (6 = forward).
    /// Windows are in ticks (60 per second) and are tuning values.
    /// </summary>
    public static class MotionLibrary
    {
        public static List<MotionPattern> CreateDefault()
        {
            const Buttons attacks = Buttons.Attacks;

            // 236: down, down-forward, forward.
            MotionPattern qcf = MotionPattern.OnButton("236", CommandId.QuarterCircleForward, 30, attacks)
                .Then(2, 10).Then(3, 10).Then(6, 8);

            // 623: forward, down, down-forward. Walking forward into a 236 also gives 623 (priority wins),
            // like in most fighting games; 41236 can be used to force the 236.
            MotionPattern dp = MotionPattern.OnButton("623", CommandId.DragonPunch, 40, attacks)
                .Then(6, 12).Then(2, 10).Then(3, 8);
            // Common shortcut: 323.
            MotionPattern dpShortcut = MotionPattern.OnButton("323", CommandId.DragonPunch, 40, attacks)
                .Then(3, 12).Then(2, 10).Then(3, 8);

            // 41236: back, down, forward (diagonals in between are allowed but not required).
            MotionPattern hcf = MotionPattern.OnButton("41236", CommandId.HalfCircleForward, 50, attacks)
                .Then(4, 12).Then(2, 12).Then(6, 8);

            // 22: down, (release), down.
            MotionPattern downDown = MotionPattern.OnButton("22", CommandId.DownDown, 20, attacks)
                .Then(Numpad.Down, 14).Then(Numpad.NotDown, 14).Then(Numpad.Down, 8);

            // 66: forward, neutral (or back/up, but never down or a forward diagonal), forward.
            // Triggered by the second forward, no button. The steps are contiguous so the down
            // directions of 6236 / 623 can't be read as the gap of a 66.
            ushort tapGap = Numpad.NotForward & Numpad.NotDown;
            MotionPattern doubleTapForward = MotionPattern.OnDirectionEntered("66", CommandId.DashForward, 60)
                .Then(6, 10, contiguous: true).Then(tapGap, 10, contiguous: true).Then(6, 0);

            // Dash button: back + Dash is a back dash; any other direction is a forward dash.
            MotionPattern dashBack = MotionPattern.OnButton("D+4", CommandId.DashBack, 61, Buttons.Dash)
                .Then(Numpad.Back, 2);
            MotionPattern dashForward = MotionPattern.OnButton("D", CommandId.DashForward, 60, Buttons.Dash);

            // Plain attack press (5A, 2B, 6C, j.A...). Always matches, so it must have the lowest priority.
            MotionPattern normal = MotionPattern.OnButton("normal", CommandId.Normal, 0, attacks);

            return new List<MotionPattern>
            {
                qcf,
                qcf.Mirrored("214", CommandId.QuarterCircleBack),
                dp,
                dpShortcut,
                dp.Mirrored("421", CommandId.ReverseDragonPunch),
                dpShortcut.Mirrored("121", CommandId.ReverseDragonPunch),
                hcf,
                hcf.Mirrored("63214", CommandId.HalfCircleBack),
                downDown,
                doubleTapForward,
                doubleTapForward.Mirrored("44", CommandId.DashBack),
                dashBack,
                dashForward,
                normal,
            };
        }
    }
}
