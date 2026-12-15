using UnityEngine;

namespace OpenCity.Vehicle
{
    /// <summary>Forces a single tyre hands to the body, in the wheel frame, plus how close it is to the grip limit.</summary>
    public readonly struct TyreForces
    {
        /// <summary>Along the wheel's right axis, newtons; positive is to the right of the car.</summary>
        public readonly float Lateral;

        /// <summary>Along the wheel's forward axis, newtons; positive pushes the car forward.</summary>
        public readonly float Longitudinal;

        /// <summary>Resultant divided by the friction-circle limit; 1 means the tyre is sliding.</summary>
        public readonly float Saturation;

        public TyreForces(float lateral, float longitudinal, float saturation)
        {
            Lateral = lateral;
            Longitudinal = longitudinal;
            Saturation = saturation;
        }
    }

    /// <summary>
    /// Pacejka-lite: a magic-formula shape with a designer-set peak and falloff, plus a friction circle, so the car
    /// slides progressively instead of snapping — pure maths, evaluated twice per wheel per step.
    /// </summary>
    public readonly struct TyreModel
    {
        /// <summary>Peak friction coefficient (dimensionless), the D term of the magic formula times load.</summary>
        public readonly float Friction;

        /// <summary>Slip angle at which lateral force peaks, in radians.</summary>
        public readonly float PeakSlipAngle;

        /// <summary>Slip ratio at which longitudinal force peaks, dimensionless.</summary>
        public readonly float PeakSlipRatio;

        /// <summary>Slip, in multiples of the peak, at which the force has decayed to the slide value.</summary>
        public readonly float FalloffSpan;

        readonly float m_ShapeExponent;
        readonly float m_ShapeStiffness;
        readonly float m_SlideValue;
        readonly AnimationCurve m_ShapeCurve;

        /// <summary>
        /// Builds the curve. <paramref name="slideRatio"/> is the force at full slide as a fraction of the peak
        /// (0.72 = the tyre keeps 72 % of its grip once sliding), reached <paramref name="falloffSpan"/> peak
        /// slips after the peak and held from there on.
        /// </summary>
        public TyreModel(float friction, float peakSlipAngle, float peakSlipRatio, float slideRatio,
            float falloffSpan = 2f, AnimationCurve shapeCurve = null)
        {
            Friction = Mathf.Max(0f, friction);
            PeakSlipAngle = Mathf.Max(1e-4f, peakSlipAngle);
            PeakSlipRatio = Mathf.Max(1e-4f, peakSlipRatio);
            FalloffSpan = Mathf.Max(0.25f, falloffSpan);
            m_ShapeCurve = shapeCurve != null && shapeCurve.length > 1 ? shapeCurve : null;

            // C controls the falloff: the magic formula's asymptote is sin(C*pi/2), so inverting that for the
            // wanted slide ratio keeps the peak exactly at 1.0 and the tail exactly at slideRatio.
            m_SlideValue = Mathf.Clamp(slideRatio, 0.05f, 0.99f);
            m_ShapeExponent = Mathf.Clamp(2f - (2f / Mathf.PI) * Mathf.Asin(m_SlideValue), 1.05f, 1.95f);
            // B places the peak at normalised slip 1: sin peaks where C*atan(K*n) = pi/2.
            m_ShapeStiffness = Mathf.Tan(Mathf.PI / (2f * m_ShapeExponent));
        }

        /// <summary>
        /// Normalised force for a normalised slip n = |slip| / peak. Up to the peak it is the magic formula
        /// sin(C*atan(K*n)) (0 at rest, 1 at n = 1); past the peak the magic formula is blended towards the slide
        /// value with a smoothstep, so a designer's "72 % left when sliding" is reached at a slip you can see on
        /// track instead of only in the limit.
        /// </summary>
        public float Shape(float normalisedSlip)
        {
            float n = Mathf.Abs(normalisedSlip);
            if (m_ShapeCurve != null) return Mathf.Max(0f, m_ShapeCurve.Evaluate(n));

            float magic = Mathf.Sin(m_ShapeExponent * Mathf.Atan(m_ShapeStiffness * n));
            if (n <= 1f) return magic;

            float t = Mathf.Clamp01((n - 1f) / FalloffSpan);
            float blend = t * t * (3f - 2f * t);
            return Mathf.Lerp(magic, m_SlideValue, blend);
        }

        /// <summary>Lateral force in newtons; sign opposes the slide, so a car sliding right is pushed left.</summary>
        public float LateralForce(float slipAngle, float normalLoad)
        {
            if (normalLoad <= 0f) return 0f;
            float sign = -Mathf.Sign(slipAngle);
            return sign * Friction * normalLoad * Shape(slipAngle / PeakSlipAngle);
        }

        /// <summary>Longitudinal force in newtons; positive slip ratio (wheel faster than ground) drives forward.</summary>
        public float LongitudinalForce(float slipRatio, float normalLoad)
        {
            if (normalLoad <= 0f) return 0f;
            float sign = Mathf.Sign(slipRatio);
            return sign * Friction * normalLoad * Shape(slipRatio / PeakSlipRatio);
        }

        /// <summary>
        /// Both axes at once, clamped to the friction circle (Fx^2 + Fy^2) &lt;= (mu*Fz)^2, so asking for drive and
        /// cornering at the same time cannot create grip out of nothing.
        /// </summary>
        public TyreForces Evaluate(float slipAngle, float slipRatio, float normalLoad)
        {
            if (normalLoad <= 0f) return default;

            float fx = LongitudinalForce(slipRatio, normalLoad);
            float fy = LateralForce(slipAngle, normalLoad);
            float limit = Friction * normalLoad;
            float magnitude = Mathf.Sqrt(fx * fx + fy * fy);

            if (magnitude > limit && magnitude > 1e-6f)
            {
                float scale = limit / magnitude;
                fx *= scale;
                fy *= scale;
                magnitude = limit;
            }

            float saturation = limit > 1e-6f ? magnitude / limit : 0f;
            return new TyreForces(fy, fx, saturation);
        }

        /// <summary>Slip angle in radians from body-frame velocities, with a floor so the angle stays bounded at a crawl.</summary>
        public static float SlipAngle(float forwardVelocity, float lateralVelocity, float speedFloor)
        {
            float denominator = Mathf.Max(Mathf.Abs(forwardVelocity), Mathf.Max(speedFloor, 1e-3f));
            return Mathf.Atan2(lateralVelocity, denominator);
        }

        /// <summary>Slip ratio from the tread speed and the ground speed, normalised by ground speed with a floor.</summary>
        public static float SlipRatio(float treadSpeed, float forwardVelocity, float speedFloor)
        {
            float denominator = Mathf.Max(Mathf.Abs(forwardVelocity), Mathf.Max(speedFloor, 1e-3f));
            return (treadSpeed - forwardVelocity) / denominator;
        }
    }
}
