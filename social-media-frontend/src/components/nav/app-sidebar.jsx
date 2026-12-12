
import React, { useEffect, useState } from 'react'
import { Sidebar, SidebarContent, SidebarFooter, SidebarHeader, SidebarMenu } from '../ui/sidebar'
import AccountSwitcher from './account-switcher';
import NavMain from './nav-main';
import { IconChecks, IconHome, IconMessageCircle, IconReportAnalytics, IconShieldOff } from '@tabler/icons-react';
import { useAuth } from '@/context/useAuthContext';
import NavUser from './nav-user';


export const MainMenu =
[
    {
        title:"Dashboard",
        url:"/",
        icon: IconHome
    },
    {
        title:"Comments",
        url:"/comments",
        icon: IconMessageCircle
    },
    {
        title:"Spam",
        url:"/spam",
        icon: IconShieldOff
    },
    {
        title:"Moderation",
        url:"/moderation",
        icon: IconChecks
    },
    {
        title:"Analysis",
        url:"/analysis",
        icon: IconReportAnalytics
    }
]

function AppSidebar(props) {
    const {currentUser} = useAuth();
    

    const [accounts,setAccounts] = useState([]);
    useEffect(()=>{


    },[]);


    return (
        <Sidebar collapsible='icon' {...props}>
            <SidebarHeader>
                <SidebarMenu>
                    <AccountSwitcher accounts={accounts} />
                </SidebarMenu>
            </SidebarHeader>
            <SidebarContent>
                <NavMain items={MainMenu}/>
            </SidebarContent>
            <SidebarFooter>
                <NavUser user={currentUser}/>
            </SidebarFooter>
        </Sidebar>
    )
}

export default AppSidebar