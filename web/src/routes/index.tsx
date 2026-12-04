import { createBrowserRouter } from "react-router";
import { AppLayout } from "@/components/app-layout";
import { LoginPage } from "@/features/auth/login-page";
import {
  ForgotPasswordPage,
  ResetPasswordPage,
} from "@/features/auth/password-pages";
import { SignupPage } from "@/features/auth/signup-page";
import { VerifyEmailPage } from "@/features/auth/verify-email-page";
import { BillingPage } from "@/features/billing/billing-page";
import { PayPage } from "@/features/billing/pay-page";
import { ChannelsPage } from "@/features/channels/channels-page";
import { VerifyChannelPage } from "@/features/channels/verify-channel-page";
import { IncidentsPage } from "@/features/incidents/incidents-page";
import { LandingPage } from "@/features/marketing/landing-page";
import { DashboardPage } from "@/features/monitors/dashboard-page";
import { MonitorFormPage } from "@/features/monitors/monitor-form-page";
import {
  HostStatusPage,
  PublicStatusPage,
} from "@/features/status-pages/public-status-page";
import { customDomainHost } from "@/lib/custom-domain";
import { StatusPageFormPage } from "@/features/status-pages/status-page-form-page";
import { StatusPagesPage } from "@/features/status-pages/status-pages-page";
import { RequireAuth } from "./require-auth";
import { NotFoundPage } from "./simple-pages";
import { SettingsPage } from "@/features/settings/settings-page";

// Long text that few visitors open, so it's loaded on demand.
const loading = {
  HydrateFallback: () => (
    <p role="status" className="p-6 text-muted-foreground">
      Loading…
    </p>
  ),
};

const policy = (name: "PrivacyPage" | "TermsPage" | "RefundPage") => ({
  lazy: async () => ({
    Component: (await import("@/features/marketing/policy-pages"))[name],
  }),
  ...loading,
});

const manual = (name: "HelpPage" | "PublicHelpPage") => ({
  lazy: async () => ({
    Component: (await import("@/features/help/help-page"))[name],
  }),
  ...loading,
});

export const router = createBrowserRouter([
  {
    path: "/",
    // On a customer's own domain, the front page is their status page.
    element: customDomainHost ? (
      <HostStatusPage host={customDomainHost} />
    ) : (
      <LandingPage />
    ),
  },
  { path: "/help", ...manual("PublicHelpPage") },
  { path: "/privacy", ...policy("PrivacyPage") },
  { path: "/terms", ...policy("TermsPage") },
  { path: "/refunds", ...policy("RefundPage") },
  { path: "/signup", element: <SignupPage /> },
  { path: "/login", element: <LoginPage /> },
  // Paddle's payment link. Public, because its emails send people here.
  { path: "/pay", element: <PayPage /> },
  // The paths below are the ones in the emails the API sends.
  { path: "/verify-email", element: <VerifyEmailPage /> },
  { path: "/forgot-password", element: <ForgotPasswordPage /> },
  { path: "/reset-password", element: <ResetPasswordPage /> },
  { path: "/verify-channel", element: <VerifyChannelPage /> },
  // Public: outside RequireAuth, so visitors are never asked to log in.
  { path: "/s/:slug", element: <PublicStatusPage /> },
  {
    path: "/app",
    element: <RequireAuth />,
    children: [
      {
        element: <AppLayout />,
        children: [
          { index: true, element: <DashboardPage /> },
          { path: "monitors/new", element: <MonitorFormPage /> },
          {
            path: "monitors/:id",
            // Loaded on demand: it brings the chart library with it.
            lazy: async () => ({
              Component: (
                await import("@/features/monitors/monitor-detail-page")
              ).MonitorDetailPage,
            }),
            HydrateFallback: () => (
              <p role="status" className="p-6 text-muted-foreground">
                Loading…
              </p>
            ),
          },
          { path: "monitors/:id/edit", element: <MonitorFormPage /> },
          { path: "incidents", element: <IncidentsPage /> },
          { path: "channels", element: <ChannelsPage /> },
          { path: "status-pages", element: <StatusPagesPage /> },
          { path: "status-pages/new", element: <StatusPageFormPage /> },
          { path: "status-pages/:id/edit", element: <StatusPageFormPage /> },
          { path: "billing", element: <BillingPage /> },
          { path: "settings", element: <SettingsPage /> },
          { path: "help", ...manual("HelpPage") },
        ],
      },
    ],
  },
  { path: "*", element: <NotFoundPage /> },
]);
