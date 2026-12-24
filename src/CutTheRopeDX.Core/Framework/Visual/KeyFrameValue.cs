namespace CutTheRopeDX.Framework.Visual
{
    /// <summary>
    /// Holds all possible parameter types for a keyframe (action, position, scale, rotation, skew, color).
    /// The parameters are structs stored in place, because a Flash XML skin holds tens of thousands of these.
    /// </summary>
    internal sealed class KeyFrameValue
    {
        /// <summary>
        /// Position parameters.
        /// </summary>
        public PosParams pos;

        /// <summary>
        /// Scale parameters.
        /// </summary>
        public ScaleParams scale;

        /// <summary>
        /// Rotation parameters.
        /// </summary>
        public RotationParams rotation;

        /// <summary>
        /// Skew parameters.
        /// </summary>
        public SkewParams skew;

        /// <summary>
        /// Color parameters.
        /// </summary>
        public ColorParams color;

        /// <summary>
        /// Action parameters.
        /// </summary>
        public ActionParams action;
    }
}
