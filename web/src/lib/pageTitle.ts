/** The page part of the browser tab title (WCAG 2.4.2): the page's heading, whitespace collapsed, or null when it has none yet. */
export function pageHeading(text: string | null | undefined): string | null {
  const heading = (text ?? "").replace(/\s+/g, " ").trim();
  return heading === "" ? null : heading;
}
