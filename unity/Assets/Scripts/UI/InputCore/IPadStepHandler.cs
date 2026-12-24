namespace BakAgain.UI.InputCore {
    /// <summary>
    /// A screen whose pages a pad's Previous (LB) and Next (RB) buttons turn, as the inventory's party
    /// members. The keyboard's Tab and Backspace still walk the widgets. <see cref="MenuLayerHost"/> reads it.
    /// </summary>
    public interface IPadStepHandler {
        /// <param name="step">-1 for Previous, +1 for Next.</param>
        void OnPadStep(int step);
    }
}
