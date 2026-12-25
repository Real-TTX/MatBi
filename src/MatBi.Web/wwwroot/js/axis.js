/* Which names of a time axis are written. No page in here. */

/** Every how many-th name fits. They are counted from the end, because the newest day or month is the one people look for.
    room: width of the axis, wide: width of the longest name, ends: the last name ends at the edge instead of standing below its point. */
export function every(count, room, wide, ends) {
  if (count < 2) { return 1; }
  const apart = room / (ends ? count - 1 : count), needed = ends ? wide * 1.5 + 8 : wide + 8;
  return Math.max(1, Math.ceil(needed / Math.max(1, apart)));
}

/** Whether the name at this place is written. */
export const written = (at, count, step) => (count - 1 - at) % step === 0;
