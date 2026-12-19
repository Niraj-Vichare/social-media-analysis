import { BarChart3, LayoutDashboard, MessageSquare, Settings, ShieldAlert, ShieldCheck } from "lucide-react";

/** Primary navigation (also used for the header title). Order = sidebar order. */
export const NAV_ITEMS = [
  { title: "Dashboard", url: "/", icon: LayoutDashboard },
  { title: "Comments", url: "/comments", icon: MessageSquare },
  { title: "Moderation", url: "/moderation", icon: ShieldCheck },
  { title: "Spam feed", url: "/spam", icon: ShieldAlert },
  { title: "Analytics", url: "/analytics", icon: BarChart3 },
  { title: "Settings", url: "/settings", icon: Settings },
];
