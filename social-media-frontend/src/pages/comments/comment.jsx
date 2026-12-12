import { Button } from '@base-ui/react'
import { IconDownload } from '@tabler/icons-react'
import React, { useState } from 'react'


function Comment() {
  const [search, setSearch] = useState('')
  const [labelFilter, setLabelFilter] = useState('all')
  const [statusFilter, setStatusFilter] = useState('all')
  const [page, setPage] = useState(1)
  const [expandedId, setExpandedId] = useState(null)
  const pageSize = 6


  return (
    <div className="space-y-6 border-b-amber-50">
      <div className="flex items-center justify-between">
        <div>
          <h1 className="text-2xl font-semibold">Comments</h1>
          <p className="text-sm text-muted-foreground mt-0.5">View and manage your comments.</p>
        </div>
      </div>
      
      
    </div>
  )
}

export default Comment
