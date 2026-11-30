import { useMutation, useQuery } from "@tanstack/react-query";
import {
  ActivityIcon,
  BellIcon,
  CreditCardIcon,
  GlobeIcon,
  LayoutDashboardIcon,
  LogOutIcon,
  SettingsIcon,
  TriangleAlertIcon,
  UserIcon,
} from "lucide-react";
import { Link, Outlet, useLocation } from "react-router";
import { ProblemAlert } from "@/components/problem-alert";
import { ThemeToggle } from "@/components/theme-toggle";
import { Button } from "@/components/ui/button";
import {
  DropdownMenu,
  DropdownMenuContent,
  DropdownMenuItem,
  DropdownMenuLabel,
  DropdownMenuSeparator,
  DropdownMenuTrigger,
} from "@/components/ui/dropdown-menu";
import {
  Sidebar,
  SidebarContent,
  SidebarGroup,
  SidebarGroupContent,
  SidebarHeader,
  SidebarInset,
  SidebarMenu,
  SidebarMenuButton,
  SidebarMenuItem,
  SidebarProvider,
  SidebarTrigger,
  useSidebar,
} from "@/components/ui/sidebar";
import { api } from "@/lib/api";
import { signOut } from "@/lib/auth";
import type { Account } from "@/lib/types";

const pages = [
  { to: "/app", label: "Dashboard", icon: LayoutDashboardIcon },
  { to: "/app/incidents", label: "Incidents", icon: TriangleAlertIcon },
  { to: "/app/channels", label: "Channels", icon: BellIcon },
  { to: "/app/status-pages", label: "Status pages", icon: GlobeIcon },
  { to: "/app/billing", label: "Billing", icon: CreditCardIcon },
  { to: "/app/settings", label: "Settings", icon: SettingsIcon },
];

function Navigation() {
  const { pathname } = useLocation();
  const { setOpenMobile } = useSidebar();
  // The monitor pages belong to the dashboard.
  const isActive = (to: string) =>
    to === "/app"
      ? pathname === "/app" || pathname.startsWith("/app/monitors")
      : pathname.startsWith(to);

  return (
    <SidebarMenu>
      {pages.map(({ to, label, icon: Icon }) => (
        <SidebarMenuItem key={to}>
          <SidebarMenuButton asChild isActive={isActive(to)}>
            <Link
              to={to}
              aria-current={isActive(to) ? "page" : undefined}
              onClick={() => setOpenMobile(false)}
            >
              <Icon />
              <span>{label}</span>
            </Link>
          </SidebarMenuButton>
        </SidebarMenuItem>
      ))}
    </SidebarMenu>
  );
}

export function AppLayout() {
  const account = useQuery({
    queryKey: ["account"],
    queryFn: () => api<Account>("/account"),
  });
  const logOut = useMutation({ mutationFn: signOut });

  return (
    <SidebarProvider>
      <Sidebar>
        <SidebarHeader className="flex-row items-center gap-2 px-4 py-3 font-semibold">
          <ActivityIcon className="size-5" />
          PingWatch
        </SidebarHeader>
        <SidebarContent>
          <SidebarGroup>
            <SidebarGroupContent>
              <nav aria-label="Main">
                <Navigation />
              </nav>
            </SidebarGroupContent>
          </SidebarGroup>
        </SidebarContent>
      </Sidebar>
      <SidebarInset className="min-w-0">
        <header className="flex h-14 items-center gap-2 border-b px-4">
          <SidebarTrigger />
          <div className="ml-auto flex items-center gap-2">
            <ThemeToggle />
            <DropdownMenu>
              <DropdownMenuTrigger asChild>
                <Button variant="outline">
                  <UserIcon />
                  <span className="max-w-40 truncate">
                    {account.data?.name ?? "Account"}
                  </span>
                </Button>
              </DropdownMenuTrigger>
              <DropdownMenuContent align="end" className="min-w-48">
                {account.data && (
                  <>
                    <DropdownMenuLabel className="capitalize">
                      {account.data.plan} plan
                    </DropdownMenuLabel>
                    <DropdownMenuSeparator />
                  </>
                )}
                <DropdownMenuItem onSelect={() => logOut.mutate()}>
                  <LogOutIcon />
                  Log out
                </DropdownMenuItem>
              </DropdownMenuContent>
            </DropdownMenu>
          </div>
        </header>
        <div className="mx-auto grid w-full max-w-5xl content-start gap-6 p-4 md:p-6">
          <ProblemAlert error={logOut.error} />
          <Outlet />
        </div>
      </SidebarInset>
    </SidebarProvider>
  );
}
