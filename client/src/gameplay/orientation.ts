import type { QuaternionPayload } from "../world/types";

/** Splits a rotation into yaw and pitch. The server composes yaw * pitch without roll, so half-angles separate. */
export function toYawPitch(rotation: QuaternionPayload): { yaw: number; pitch: number } {
  const halfPitchSin = Math.hypot(rotation.x, rotation.z);
  const pitchSign = Math.abs(rotation.w) > Math.abs(rotation.y)
    ? Math.sign(rotation.x * rotation.w)
    : -Math.sign(rotation.z * rotation.y);
  return {
    yaw: 2 * Math.atan2(rotation.y, rotation.w),
    pitch: pitchSign * 2 * Math.asin(Math.min(1, halfPitchSin)),
  };
}
