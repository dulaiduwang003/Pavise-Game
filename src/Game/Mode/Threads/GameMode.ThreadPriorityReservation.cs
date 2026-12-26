namespace PaviseApp
{
    internal partial class GameMode
    {
        private ThreadPriorityReservation criticalPriorityReservation;

        private bool ReleaseCriticalThreadPriorityReservation()
        {
            lock (ThreadPriorityReservation.Gate)
            {
                if (criticalPriorityReservation == null) return true;
                if (!FrameCoordination.ReleaseReservedPriority()) return false;
                criticalPriorityReservation.Dispose();
                criticalPriorityReservation = null;
                return true;
            }
        }
    }
}
