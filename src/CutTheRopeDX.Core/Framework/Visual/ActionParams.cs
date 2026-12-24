using System.Collections.Generic;

namespace CutTheRopeDX.Framework.Visual
{
    /// <summary>
    /// Contains the set of <see cref="TimelineAction"/> instances associated with an action keyframe.
    /// </summary>
    internal struct ActionParams
    {
        /// <summary>
        /// List of actions to execute when this keyframe is reached.
        /// </summary>
        public List<TimelineAction> actionSet;
    }
}
