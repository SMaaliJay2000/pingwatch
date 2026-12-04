/**
 * The web server marks its copy of the page for customers' own domains. There, the app is only a
 * status page, and this is the name it is asked for.
 */
export const customDomainHost: string | null = document.querySelector(
  'meta[name="pingwatch-custom-domain"]',
)
  ? window.location.hostname.toLowerCase()
  : null;
