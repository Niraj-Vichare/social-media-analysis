import { Button } from "@base-ui/react"
import { IconChevronDown } from "@tabler/icons-react";
import { createColumnHelper } from "@tanstack/react-table"

const col = createColumnHelper()

export const commentColumns = [
    col.display({
        id: "expand",
        header: () => null,
        cell: ({ row }) => (
            <Button onClick={(e)=>{e.stopPropagation(); row.toggleExpanded()}} variant="ghost" size="icon" className="flex items-center justify-center text-muted-foreground">
                {row.getIsExpanded() ? <IconChevronDown size={14} className="rotate-180 transition-transform" /> : <IconChevronDown size={14} className="transition-transform" />}
            </Button>
        ),
    }),

    col.accessor("username", {
        header: "User",
        cell: info => <span>{info.getValue()}</span>,
    }),
    col.accessor("text", {
        header: "Comment",
        cell: info => <span>{info.getValue()}</span>,
    }),
    
]