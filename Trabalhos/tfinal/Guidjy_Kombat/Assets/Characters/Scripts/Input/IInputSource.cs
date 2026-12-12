namespace Characters.InputHandling
{
    /// <summary>
    /// Something that can play a fighter's controls in place of a device (the CPU). <see cref="FighterInput"/>
    /// calls <see cref="Sample"/> once per fixed tick, at the start of the fighter's FixedUpdate.
    /// </summary>
    public interface IInputSource
    {
        /// <summary>This tick's controls. <see cref="InputFrame.dir"/> is absolute (screen space), like a pad's.</summary>
        InputFrame Sample();
    }
}
