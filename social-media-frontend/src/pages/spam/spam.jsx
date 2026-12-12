import React, { useState } from 'react'
import { Card, CardContent } from '@/components/ui/card'
import { Badge } from '@/components/ui/badge'
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select'
import { IconKey, IconBolt, IconCopy, IconUserExclamation } from '@tabler/icons-react'

const SPAM_COMMENTS = [
  {
    id: 1, username: '@mk_rapid', initials: 'MR', avatarColor: 'bg-amber-100 text-amber-800',
    text: 'Follow me follow me follow me link in bio DM for collab', score: 0.94, time: '2 min ago',
    signals: [
      { name: 'Keyword match', icon: IconKey, score: 0.90, color: 'bg-red-500' },
      { name: 'Velocity', icon: IconBolt, score: 0.71, color: 'bg-amber-500' },
      { name: 'Duplicate hash', icon: IconCopy, score: 0.55, color: 'bg-amber-400' },
    ]
  },
  {
    id: 2, username: '@spammy_promo', initials: 'SP', avatarColor: 'bg-red-100 text-red-800',
    text: 'Check my page for FREE giveaway!!! Only 24hrs left', score: 0.89, time: '14 min ago',
    signals: [
      { name: 'Keyword match', icon: IconKey, score: 0.88, color: 'bg-red-500' },
      { name: 'Username pattern', icon: IconUserExclamation, score: 0.65, color: 'bg-amber-500' },
    ]
  },
  {
    id: 3, username: '@promobot99', initials: 'PB', avatarColor: 'bg-red-100 text-red-800',
    text: 'Earn $500/day working from home! DM me for details! 100% legit', score: 0.97, time: '31 min ago',
    signals: [
      { name: 'Keyword match', icon: IconKey, score: 0.96, color: 'bg-red-500' },
      { name: 'Velocity', icon: IconBolt, score: 0.88, color: 'bg-red-400' },
      { name: 'Username pattern', icon: IconUserExclamation, score: 0.70, color: 'bg-amber-500' },
      { name: 'Duplicate hash', icon: IconCopy, score: 0.60, color: 'bg-amber-400' },
    ]
  },
  {
    id: 4, username: '@free_stuff_123', initials: 'FS', avatarColor: 'bg-orange-100 text-orange-800',
    text: 'Like and follow for a chance to win an iPhone 15! Comment done below', score: 0.83, time: '1 hr ago',
    signals: [
      { name: 'Keyword match', icon: IconKey, score: 0.82, color: 'bg-red-500' },
      { name: 'Username pattern', icon: IconUserExclamation, score: 0.58, color: 'bg-amber-500' },
    ]
  },
]

function ScoreBar({ score, color }) {
  return (
    <div className="h-1.5 flex-1 rounded-full bg-muted overflow-hidden">
      <div className={`h-full rounded-full ${color}`} style={{ width: `${score * 100}%` }} />
    </div>
  )
}

function SpamCard({ comment }) {
  const scoreColor = comment.score >= 0.9 ? 'bg-red-100 text-red-800' : 'bg-red-50 text-red-700'
  return (
    <Card>
      <CardContent className="pt-5 space-y-4">
        {/* Header */}
        <div className="flex items-start justify-between gap-3">
          <div className="flex items-center gap-3">
            <div className={`size-9 rounded-full flex items-center justify-center text-sm font-medium flex-shrink-0 ${comment.avatarColor}`}>
              {comment.initials}
            </div>
            <div>
              <p className="text-sm font-medium">{comment.username}</p>
              <p className="text-xs text-muted-foreground">{comment.time}</p>
            </div>
          </div>
          <span className={`text-xs font-semibold px-3 py-1 rounded-full flex-shrink-0 ${scoreColor}`}>
            Score {comment.score.toFixed(2)}
          </span>
        </div>

        {/* Comment text */}
        <div className="bg-muted/50 rounded-lg px-4 py-3 text-sm text-muted-foreground">
          "{comment.text}"
        </div>

        {/* Signals */}
        <div className="space-y-2">
          <p className="text-xs font-medium text-muted-foreground uppercase tracking-wide">Why flagged</p>
          {comment.signals.map((s) => {
            const Icon = s.icon
            return (
              <div key={s.name} className="flex items-center gap-3">
                <Icon size={14} className="text-muted-foreground flex-shrink-0" />
                <span className="text-xs text-muted-foreground w-32 flex-shrink-0">{s.name}</span>
                <ScoreBar score={s.score} color={s.color} />
                <span className="text-xs font-medium w-8 text-right flex-shrink-0">{s.score.toFixed(2)}</span>
              </div>
            )
          })}
        </div>
      </CardContent>
    </Card>
  )
}

function Spam() {
  const [signalFilter, setSignalFilter] = useState('all')

  const filtered = signalFilter === 'all'
    ? SPAM_COMMENTS
    : SPAM_COMMENTS.filter(c => c.signals.some(s => s.name.toLowerCase().includes(signalFilter)))

  return (
    <div className="space-y-4">
      <div className="flex items-center justify-between">
        <div>
          <h1 className="text-2xl font-semibold">Spam feed</h1>
          <p className="text-sm text-muted-foreground mt-0.5">Comments automatically blocked today</p>
        </div>
        <div className="flex items-center gap-3">
          <span className="text-xs font-medium px-3 py-1 rounded-full bg-red-100 text-red-800">
            96 blocked today
          </span>
          <Select value={signalFilter} onValueChange={setSignalFilter}>
            <SelectTrigger className="w-40"><SelectValue placeholder="Signal type" /></SelectTrigger>
            <SelectContent>
              <SelectItem value="all">All signals</SelectItem>
              <SelectItem value="keyword">Keyword match</SelectItem>
              <SelectItem value="velocity">Velocity</SelectItem>
              <SelectItem value="duplicate">Duplicate hash</SelectItem>
              <SelectItem value="username">Username pattern</SelectItem>
            </SelectContent>
          </Select>
        </div>
      </div>

      <div className="grid grid-cols-1 lg:grid-cols-2 gap-4">
        {filtered.map((c) => <SpamCard key={c.id} comment={c} />)}
      </div>

      {filtered.length === 0 && (
        <div className="text-center py-16 text-muted-foreground">
          No spam comments match this filter.
        </div>
      )}
    </div>
  )
}

export default Spam
