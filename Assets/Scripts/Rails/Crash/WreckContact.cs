using UnityEngine;

namespace TerrainEditor
{
    /// <summary>
    /// On a vehicle taking part in a crash's physics (docs/TrainCollisions.md section 6.3). On a simulated one, a hit
    /// against a vehicle of a running train derails that vehicle too (a side strike).
    /// </summary>
    [AddComponentMenu("")]
    [ExecuteAlways] // the self-test steps physics in Edit mode, where contact messages go only to these
    public class WreckContact : MonoBehaviour
    {
        internal WreckSimulator Simulator;
        internal RollingStock Vehicle;
        /// <summary>True on a vehicle thrown off the rails; false on one that only stands in the way.</summary>
        internal bool Simulated;

        private void OnCollisionEnter(Collision collision)
        {
            if (!Simulated || Simulator == null) return;
            if (Simulated && Vehicle != null && Vehicle.Train != null && collision.contactCount > 0 &&
                collision.relativeVelocity.magnitude > 1.5f && !collision.collider.TryGetComponent(out RollingStock _))
            {
                ContactPoint hit = collision.GetContact(0);
                Vehicle.Train.GroundHit(Vehicle, hit.point, hit.normal, collision.relativeVelocity.magnitude);
            }
            if (collision.relativeVelocity.magnitude > 1f && collision.contactCount > 0 &&
                TryGetComponent(out VehicleDamage damage))
            {
                ContactPoint contact = collision.GetContact(0);
                float speed = collision.relativeVelocity.magnitude;
                damage.CrumpleAt(transform.InverseTransformPoint(contact.point), transform.InverseTransformDirection(contact.normal),
                                 Mathf.Clamp(Mathf.RoundToInt(1.5f * speed), 1, 4), 2, speed);
            }
            if (collision.relativeVelocity.magnitude <= CrashConstants.BumpSpeed) return;
            if (!collision.collider.TryGetComponent(out RollingStock other) || other == Vehicle) return;
            Simulator.ReportStrike(Vehicle, other, collision.relativeVelocity);
        }
    }
}
