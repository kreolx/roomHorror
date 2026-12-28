export type QualityLevel = "low" | "medium" | "high";

export interface QualityProfile {
  readonly level: QualityLevel;
  /** Upper bound applied to window.devicePixelRatio. */
  readonly pixelRatio: number;
  readonly shadows: boolean;
  /** Reserved for the post-processing pipeline; graybox rendering has no postfx pass. */
  readonly postfx: boolean;
}

export const QUALITY_PROFILES: Readonly<Record<QualityLevel, QualityProfile>> = {
  low: {
    level: "low",
    pixelRatio: 0.85,
    shadows: false,
    postfx: false,
  },
  medium: {
    level: "medium",
    pixelRatio: 1.25,
    shadows: true,
    postfx: false,
  },
  high: {
    level: "high",
    pixelRatio: 2,
    shadows: true,
    postfx: true,
  },
};

export function selectDefaultQuality(): QualityProfile {
  const coarsePointer = window.matchMedia("(pointer: coarse)").matches;
  const limitedCpu = navigator.hardwareConcurrency > 0 && navigator.hardwareConcurrency <= 4;
  return coarsePointer || limitedCpu ? QUALITY_PROFILES.low : QUALITY_PROFILES.medium;
}
