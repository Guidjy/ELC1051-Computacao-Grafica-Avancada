using Characters.InputHandling;

namespace Characters.Combat
{
    /// <summary>Picks which normal a button press performs, from the lever direction and stance.</summary>
    public static class MoveSelector
    {
        /// <param name="relDir">Lever direction relative to facing (6 = forward).</param>
        public static MoveData Select(CharacterData character, Buttons button, byte relDir, bool grounded)
        {
            if (character == null) return null;

            if (!grounded) return Find(character, button, Stance.Air, 0);

            // Command normals (6B, 3C, 4C...) take precedence over the stance's plain normal.
            MoveData command = Find(character, button, null, relDir);
            if (command != null) return command;

            Stance stance = Numpad.In(Numpad.Down, relDir) ? Stance.Crouch : Stance.Stand;
            return Find(character, button, stance, 0)
                   ?? (stance == Stance.Crouch ? Find(character, button, Stance.Stand, 0) : null);
        }

        /// <summary>Returns the throw for this context, or null.</summary>
        public static MoveData SelectThrow(CharacterData character, bool grounded)
        {
            if (character == null) return null;
            foreach (MoveData move in character.moves)
            {
                if (move != null && move.isThrow && (move.stance == Stance.Air) == !grounded) return move;
            }
            return null;
        }

        private static MoveData Find(CharacterData character, Buttons button, Stance? stance, int commandDir)
        {
            foreach (MoveData move in character.moves)
            {
                if (move == null || move.isThrow || move.button != button) continue;
                if (IsChargedVersion(character, move)) continue;
                if (move.commandDir != commandDir) continue;
                if (stance.HasValue && move.stance != stance.Value) continue;
                if (!stance.HasValue && move.stance == Stance.Air) continue;
                return move;
            }
            return null;
        }

        private static bool IsChargedVersion(CharacterData character, MoveData move)
        {
            foreach (MoveData other in character.moves)
            {
                if (other != null && other.chargedVersion == move) return true;
            }
            return false;
        }
    }
}
