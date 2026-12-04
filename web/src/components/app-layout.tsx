import { useMutation } from "@tanstack/react-query";
import {
  BellIcon,
  ChevronDownIcon,
  CreditCardIcon,
  GlobeIcon,
  LayoutDashboardIcon,
  LifeBuoyIcon,
  LogOutIcon,
  SettingsIcon,
  SparklesIcon,
  TriangleAlertIcon,
} from "lucide-react";
import { Link, Outlet, useLocation, type LinkProps } from "react-router";
import { Logo } from "@/components/logo";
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
  SidebarFooter,
  SidebarGroup,
  SidebarGroupContent,
  SidebarGroupLabel,
  SidebarHeader,
  SidebarInset,
  SidebarMenu,
  SidebarMenuButton,
  SidebarMenuItem,
  SidebarProvider,
  SidebarTrigger,
  useSidebar,
} from "@/components/ui/sidebar";
import { signOut } from "@/lib/auth";
import { useAccount } from "@/lib/account";

const sections = [
  {
    title: "Monitoring",
    pages: [
      { to: "/app", label: "Dashboard", icon: LayoutDashboardIcon },
      { to: "/app/incidents", label: "Incidents", icon: TriangleAlertIcon },
      { to: "/app/channels", label: "Channels", icon: BellIcon },
      { to: "/app/status-pages", label: "Status pages", icon: GlobeIcon },
    ],
  },
  {
    title: "Account",
    pages: [
      { to: "/app/billing", label: "Billing", icon: CreditCardIcon },
      { to: "/app/settings", label: "Settings", icon: SettingsIcon },
      { to: "/app/help", label: "User manual", icon: LifeBuoyIcon },
    ],
  },
];

function Navigation({ pages }: { pages: (typeof sections)[number]["pages"] }) {
  const { pathname } = useLocation();
  const { setOpenMobile } = useSidebar();
  // The monitor pages belong to the dashboard.
  const isActive = (to: string) =>
    to === "/app"
      ? pathname === "/app" || pathname.startsWith("/app/monitors")
      : pathname.startsWith(to);

  return (
    <SidebarMenu className="gap-0.5">
      {pages.map(({ to, label, icon: Icon }) => (
        <SidebarMenuItem key={to}>
          <SidebarMenuButton
            asChild
            isActive={isActive(to)}
            className="h-9 gap-2.5 px-2.5 transition-colors"
          >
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

/** A sidebar link outside the menu. On a phone it closes the sidebar, as the menu does. */
function SidebarShortcut(props: LinkProps) {
  const { setOpenMobile } = useSidebar();

  return <Link {...props} onClick={() => setOpenMobile(false)} />;
}

export function AppLayout() {
  const account = useAccount();
  const logOut = useMutation({ mutationFn: signOut });
  const name = account.data?.name ?? "Account";
  const plan = account.data?.plan;

  return (
    <SidebarProvider>
      <Sidebar>
        <SidebarHeader className="h-14 justify-center border-b px-4">
          <SidebarShortcut to="/app" className="w-fit rounded-lg">
            <Logo />
          </SidebarShortcut>
        </SidebarHeader>
        <SidebarContent>
          <nav aria-label="Main">
            {sections.map((section) => (
              <SidebarGroup key={section.title}>
                <SidebarGroupLabel>{section.title}</SidebarGroupLabel>
                <SidebarGroupContent>
                  <Navigation pages={section.pages} />
                </SidebarGroupContent>
              </SidebarGroup>
            ))}
          </nav>
        </SidebarContent>
        {plan && (
          <SidebarFooter className="p-3">
            <SidebarShortcut
              to="/app/billing"
              className="flex items-center gap-3 rounded-xl border bg-background p-3 transition-colors hover:bg-muted"
            >
              <SparklesIcon
                aria-hidden="true"
                className="size-4 shrink-0 text-primary dark:text-indigo-300"
              />
              <span className="grid text-sm leading-tight">
                <span className="font-medium">
                  <span className="capitalize">{plan}</span> plan
                </span>
                <span className="text-xs text-muted-foreground">
                  {plan === "pro" ? "View usage" : "See what you can upgrade"}
                </span>
              </span>
            </SidebarShortcut>
          </SidebarFooter>
        )}
      </Sidebar>
      <SidebarInset className="min-w-0">
        <header className="sticky top-0 z-10 flex h-14 items-center gap-2 border-b bg-background/85 px-4 backdrop-blur-sm">
          <SidebarTrigger />
          <div className="ml-auto flex items-center gap-2">
            <ThemeToggle />
            <DropdownMenu>
              <DropdownMenuTrigger asChild>
                <Button variant="ghost" className="gap-2 pl-1.5">
                  <span
                    aria-hidden="true"
                    className="flex size-6 items-center justify-center rounded-full bg-primary text-xs font-semibold text-primary-foreground uppercase"
                  >
                    {/* By code point, so a name starting with an emoji stays whole. */}
                    {Array.from(name)[0]}
                  </span>
                  <span className="max-w-40 truncate">{name}</span>
                  <ChevronDownIcon className="text-muted-foreground" />
                </Button>
              </DropdownMenuTrigger>
              <DropdownMenuContent align="end" className="min-w-56">
                {account.data && (
                  <>
                    <DropdownMenuLabel className="grid gap-0.5">
                      <span className="truncate text-foreground">
                        {account.data.email}
                      </span>
                      <span className="font-normal">
                        <span className="capitalize">{account.data.plan}</span>{" "}
                        plan
                      </span>
                    </DropdownMenuLabel>
                    <DropdownMenuSeparator />
                  </>
                )}
                <DropdownMenuItem asChild>
                  <Link to="/app/settings">
                    <SettingsIcon />
                    Settings
                  </Link>
                </DropdownMenuItem>
                <DropdownMenuItem onSelect={() => logOut.mutate()}>
                  <LogOutIcon />
                  Log out
                </DropdownMenuItem>
              </DropdownMenuContent>
            </DropdownMenu>
          </div>
        </header>
        <div className="grid w-full content-start gap-6 p-4 md:p-6 lg:p-8">
          <ProblemAlert error={logOut.error} />
          <Outlet />
        </div>
      </SidebarInset>
    </SidebarProvider>
  );
}
