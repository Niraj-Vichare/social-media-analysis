import { Link, useLocation } from "react-router";
import {
  SidebarGroup,
  SidebarGroupContent,
  SidebarMenu,
  SidebarMenuButton,
  SidebarMenuItem,
  useSidebar,
} from "../ui/sidebar";

/** Sidebar navigation links; closes the mobile sheet after navigating. */
function NavMain({ items }) {
  const { pathname } = useLocation();
  const { isMobile, setOpenMobile } = useSidebar();

  return (
    <SidebarGroup>
      <SidebarGroupContent>
        <SidebarMenu>
          {items.map(({ title, url, icon: Icon }) => {
            const isActive = url === "/" ? pathname === "/" : pathname.startsWith(url);
            return (
              <SidebarMenuItem key={url}>
                <SidebarMenuButton
                  tooltip={title}
                  isActive={isActive}
                  aria-current={isActive ? "page" : undefined}
                  render={<Link to={url} onClick={() => isMobile && setOpenMobile(false)} />}
                >
                  <Icon aria-hidden="true" />
                  <span>{title}</span>
                </SidebarMenuButton>
              </SidebarMenuItem>
            );
          })}
        </SidebarMenu>
      </SidebarGroupContent>
    </SidebarGroup>
  );
}

export default NavMain;
