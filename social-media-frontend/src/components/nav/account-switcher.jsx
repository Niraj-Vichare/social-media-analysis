import React from 'react'
import { SidebarMenu, SidebarMenuButton, SidebarMenuItem } from '../ui/sidebar'
import {
  DropdownMenu, DropdownMenuContent, DropdownMenuItem,
  DropdownMenuLabel, DropdownMenuSeparator, DropdownMenuTrigger,
} from '../ui/dropdown-menu'
import { BsInstagram } from 'react-icons/bs'
import { ChevronsUpDown, Check, PlusCircle } from 'lucide-react'

function AccountSwitcher({ accounts = [], activeAccount, onSwitch }) {
  const active = activeAccount || accounts[0]

  return (
    <SidebarMenu>
      <SidebarMenuItem>
        <DropdownMenu>
          <DropdownMenuTrigger asChild>
            <SidebarMenuButton
              size="lg"
              className="data-[state=open]:bg-sidebar-accent data-[state=open]:text-sidebar-accent-foreground"
            >
              <div className="bg-sidebar-primary text-sidebar-primary-foreground flex aspect-square size-8 items-center justify-center rounded-lg">
                <BsInstagram className="size-4" />
              </div>
              <div className="grid flex-1 text-left text-sm leading-tight">
                <span className="truncate font-medium">
                  {active?.username ?? 'No account'}
                </span>
                <span className="truncate text-xs text-muted-foreground">
                  {active?.plan ?? 'Connect an account'}
                </span>
              </div>
              <ChevronsUpDown className="ml-auto size-4" />
            </SidebarMenuButton>
          </DropdownMenuTrigger>

          <DropdownMenuContent
            className="w-[--radix-dropdown-menu-trigger-width] min-w-56 rounded-lg"
            align="start"
            side="right"
            sideOffset={4}
          >
            <DropdownMenuLabel className="text-muted-foreground text-xs">
              Instagram accounts
            </DropdownMenuLabel>
            <DropdownMenuSeparator />

            {accounts.length === 0 ? (
              <DropdownMenuItem disabled className="text-xs text-muted-foreground">
                No accounts connected
              </DropdownMenuItem>
            ) : (
              accounts.map((account) => (
                <DropdownMenuItem
                  key={account.id}
                  onClick={() => onSwitch?.(account)}
                  className="gap-2 p-2 cursor-pointer"
                >
                  <div className="flex size-6 items-center justify-center rounded-sm border bg-sidebar-primary text-sidebar-primary-foreground">
                    <BsInstagram className="size-3" />
                  </div>
                  <div className="flex flex-col flex-1 min-w-0">
                    <span className="truncate text-sm font-medium">{account.username}</span>
                    <span className="truncate text-xs text-muted-foreground capitalize">{account.accountType}</span>
                  </div>
                  {active?.id === account.id && <Check className="size-4 ml-auto text-primary" />}
                </DropdownMenuItem>
              ))
            )}

            <DropdownMenuSeparator />
            <DropdownMenuItem className="gap-2 p-2 text-xs cursor-pointer">
              <PlusCircle className="size-4" />
              Connect another account
            </DropdownMenuItem>
          </DropdownMenuContent>
        </DropdownMenu>
      </SidebarMenuItem>
    </SidebarMenu>
  )
}

export default AccountSwitcher
