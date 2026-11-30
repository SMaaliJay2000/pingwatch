import { createBrowserRouter, Navigate } from "react-router";
import { AppLayout } from "@/components/app-layout";
import { LoginPage } from "@/features/auth/login-page";
import {
  ForgotPasswordPage,
  ResetPasswordPage,
} from "@/features/auth/password-pages";
import { SignupPage } from "@/features/auth/signup-page";
import { VerifyEmailPage } from "@/features/auth/verify-email-page";
import { VerifyChannelPage } from "@/features/channels/verify-channel-page";
import { DashboardPage } from "@/features/monitors/dashboard-page";
import { MonitorFormPage } from "@/features/monitors/monitor-form-page";
import { RequireAuth } from "./require-auth";
import { ComingSoonPage, NotFoundPage } from "./simple-pages";

export const router = createBrowserRouter([
  { path: "/", element: <Navigate to="/app" replace /> },
  { path: "/signup", element: <SignupPage /> },
  { path: "/login", element: <LoginPage /> },
  // The paths below are the ones in the emails the API sends.
  { path: "/verify-email", element: <VerifyEmailPage /> },
  { path: "/forgot-password", element: <ForgotPasswordPage /> },
  { path: "/reset-password", element: <ResetPasswordPage /> },
  { path: "/verify-channel", element: <VerifyChannelPage /> },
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
          { path: "incidents", element: <ComingSoonPage title="Incidents" /> },
          {
            path: "channels",
            element: <ComingSoonPage title="Alert channels" />,
          },
          {
            path: "status-pages",
            element: <ComingSoonPage title="Status pages" />,
          },
          { path: "billing", element: <ComingSoonPage title="Billing" /> },
          { path: "settings", element: <ComingSoonPage title="Settings" /> },
        ],
      },
    ],
  },
  { path: "*", element: <NotFoundPage /> },
]);
