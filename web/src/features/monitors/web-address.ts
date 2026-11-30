/** An http or https URL without a username or password, or null. "example.com" means https. */
export function parseWebAddress(input: string): URL | null {
  const text = input.trim();
  if (!text) return null;

  try {
    const url = new URL(
      /^[a-z][a-z\d+.-]*:\/\//i.test(text) ? text : `https://${text}`,
    );
    const isWeb = url.protocol === "http:" || url.protocol === "https:";
    return isWeb && url.hostname && !url.username && !url.password ? url : null;
  } catch {
    return null;
  }
}
