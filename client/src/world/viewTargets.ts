interface FloorPoint {
  readonly x: number;
  readonly z: number;
}

/** Cosine of the angle from the view direction, about 45 degrees to each side. */
const MIN_FACING = 0.7;
/** Things right below the player can be used without looking at them. */
const TOUCHING_DISTANCE = 0.4;

/** Finds the nearest thing on the floor plane within reach that the player looks at. */
export function findNearestInView<T>(
  candidates: Iterable<readonly [target: T, position: FloorPoint]>,
  viewer: FloorPoint,
  viewDirection: FloorPoint,
  maxDistance: number,
): T | null {
  const viewLength = Math.hypot(viewDirection.x, viewDirection.z);
  let nearest: T | null = null;
  let nearestDistance = maxDistance;
  for (const [target, position] of candidates) {
    const x = position.x - viewer.x;
    const z = position.z - viewer.z;
    const distance = Math.hypot(x, z);
    const facing = (x * viewDirection.x + z * viewDirection.z) / (distance * viewLength);
    if (distance < nearestDistance && (distance < TOUCHING_DISTANCE || facing > MIN_FACING)) {
      nearest = target;
      nearestDistance = distance;
    }
  }
  return nearest;
}
