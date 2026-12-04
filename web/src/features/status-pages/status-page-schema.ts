import { z } from "zod";
import { parseWebAddress } from "@/features/monitors/web-address";
import type { StatusPage } from "@/lib/types";

const slugPattern = /^[a-z0-9]+(-[a-z0-9]+)*$/;

/** Cuts a typed "/s/", or the start of a pasted page link, off an address. */
export const withoutPrefix = (text: string) =>
  text.replace(/^(?:.*\/)?s\//i, "");

export const normalizeSlug = (slug: string) =>
  withoutPrefix(slug.trim()).replace(/\/+$/, "").toLowerCase();

/** What is stored: without a pasted https://, path or final dot, in lower case. */
export const normalizeDomain = (text: string) =>
  text
    .trim()
    .replace(/^[a-z][a-z0-9+.-]*:\/\//i, "")
    .replace(/[/?#].*$/, "")
    .replace(/\.+$/, "")
    .toLowerCase();

const domainLabel = /^[a-z0-9]([a-z0-9-]{0,61}[a-z0-9])?$/;

// A name such as status.example.com: three or more parts, as a bare domain can't have a CNAME.
const isSubdomain = (domain: string) => {
  const labels = domain.split(".");
  return (
    domain.length <= 253 &&
    labels.length >= 3 &&
    labels.every((label) => domainLabel.test(label)) &&
    !/^\d+$/.test(labels[labels.length - 1])
  );
};

// The API checks everything again, including whether the address is free.
export const statusPageSchema = z
  .object({
    slug: z.string(),
    title: z.string(),
    logoUrl: z.string(),
    customDomain: z.string(),
    isPublic: z.boolean(),
    // Display names are limited by the input itself, so they need no rule here.
    monitors: z.array(
      z.object({ monitorId: z.string(), displayName: z.string() }),
    ),
  })
  .superRefine((values, context) => {
    const fail = (path: string, message: string) =>
      context.addIssue({ code: "custom", path: [path], message });

    const slug = normalizeSlug(values.slug);
    if (slug.length < 3 || slug.length > 63) {
      fail("slug", "Use 3 to 63 characters.");
    } else if (!slugPattern.test(slug)) {
      fail(
        "slug",
        "Use letters and numbers, with single hyphens between them.",
      );
    }

    const title = values.title.trim();
    if (!title) fail("title", "Enter a title.");
    else if (title.length > 200)
      fail("title", "Use 200 characters at the most.");

    const domain = normalizeDomain(values.customDomain);
    if (domain && !isSubdomain(domain)) {
      fail("customDomain", "Enter a name such as status.example.com.");
    }

    const logo = values.logoUrl.trim();
    if (logo && !(/^https:\/\//i.test(logo) && parseWebAddress(logo))) {
      fail("logoUrl", "Enter a full https URL, or leave this empty.");
    }
  });

export type StatusPageFormValues = z.infer<typeof statusPageSchema>;

export function toFormValues(
  page: StatusPage | undefined,
): StatusPageFormValues {
  return {
    slug: page?.slug ?? "",
    title: page?.title ?? "",
    logoUrl: page?.logoUrl ?? "",
    customDomain: page?.customDomain ?? "",
    isPublic: page?.isPublic ?? true,
    monitors:
      page?.monitors.map((m) => ({
        monitorId: m.monitorId,
        displayName: m.displayName ?? "",
      })) ?? [],
  };
}

export function toStatusPageRequest(values: StatusPageFormValues) {
  return {
    slug: normalizeSlug(values.slug),
    title: values.title.trim(),
    logoUrl: values.logoUrl.trim() || null,
    // Always sent: empty takes the domain off.
    customDomain: normalizeDomain(values.customDomain),
    isPublic: values.isPublic,
    monitors: values.monitors.map((m) => ({
      monitorId: m.monitorId,
      displayName: m.displayName.trim() || null,
    })),
  };
}
