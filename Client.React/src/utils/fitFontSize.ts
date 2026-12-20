/**
 * The font size at which text measuring `widthAtBase` at `base` px fits within `maxWidth`: the
 * base size when it already fits, otherwise shrunk in proportion (text width scales with font
 * size), never below `min`. An unmeasured width (0, e.g. before layout) keeps the base size.
 */
export function fitFontSize({ base, widthAtBase, maxWidth, min }: { base: number; widthAtBase: number; maxWidth: number; min: number }): number {
  if (widthAtBase <= 0 || maxWidth <= 0 || widthAtBase <= maxWidth) return base;
  return Math.max(min, base * maxWidth / widthAtBase);
}
