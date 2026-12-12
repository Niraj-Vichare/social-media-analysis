import React, { useState } from 'react'
import { Card, CardContent } from '@/components/ui/card'
import { Button } from '@/components/ui/button'
import { IconKey, IconBolt, IconCircleCheck, IconBan } from '@tabler/icons-react'

const QUEUE = [
  {
    id: 1, username: '@a.b99', initials: 'AB', avatarColor: 'bg-purple-100 text-purple-800',
    text: 'Why is your skin so perfect omg teach me', score: 0.51, label: 'Question',
    labelColor: 'bg-blue-100 text-blue-800', time: '5 min ago',
    signals: [{ name: 'Keyword', icon: IconKey, score: 0.55 }, { name: 'Velocity', icon: IconBolt, score: 0.42 }],
  },
  {
    id: 2, username: '@lakshmi.k', initials: 'LK', avatarColor: 'bg-teal-100 text-teal-800',
    text: 'Can you share the product link in your bio please??', score: 0.44, label: 'Question',
    labelColor: 'bg-blue-100 text-blue-800', time: '12 min ago',
    signals: [{ name: 'Keyword', icon: IconKey, score: 0.44 }],
  },
  {
    id: 3, username: '@deals_finder', initials: 'DF', avatarColor: 'bg-orange-100 text-orange-800',
    text: 'I found this same product much cheaper somewhere else lol', score: 0.48, label: 'Negative',
    labelColor: 'bg-amber-100 text-amber-800', time: '28 min ago',
    signals: [{ name: 'Keyword', icon: IconKey, score: 0.48 }, { name: 'Velocity', icon: IconBolt, score: 0.40 }],
  },
  {
    id: 4, username: '@r.mehta22', initials: 'RM', avatarColor: 'bg-blue-100 text-blue-800',
    text: 'DM me if you want to collab on something exciting!', score: 0.62, label: 'Question',
    labelColor: 'bg-blue-100 text-blue-800', time: '45 min ago',
    signals: [{ name: 'Keyword', icon: IconKey, score: 0.62 }, { name: 'Velocity', icon: IconBolt, score: 0.50 }],
  },
]

function ModerationCard({ comment, onVerdict }) {
  return (
    <Card>
      <CardContent className="pt-5 space-y-4">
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
          <span className="text-xs font-semibold px-3 py-1 rounded-full bg-amber-100 text-amber-800 flex-shrink-0">
            Score {comment.score.toFixed(2)}
          </span>
        </div>

        <div className="bg-muted/50 rounded-lg px-4 py-3 text-sm text-foreground">
          "{comment.text}"
        </div>

        <div className="flex flex-wrap items-center gap-2 text-xs text-muted-foreground">
          <span className={`px-2 py-0.5 rounded-full font-medium ${comment.labelColor}`}>{comment.label}</span>
          {comment.signals.map(s => {
            const Icon = s.icon
            return (
              <span key={s.name} className="flex items-center gap-1">
                <Icon size={12} /> {s.name}: {s.score.toFixed(2)}
              </span>
            )
          })}
        </div>

        <div className="flex gap-2 pt-1">
          <Button
            variant="outline"
            size="sm"
            className="flex-1 gap-2 border-emerald-200 text-emerald-700 hover:bg-emerald-50"
            onClick={() => onVerdict(comment.id, 'approved')}
          >
            <IconCircleCheck size={16} /> Not spam
          </Button>
          <Button
            variant="outline"
            size="sm"
            className="flex-1 gap-2 border-red-200 text-red-700 hover:bg-red-50"
            onClick={() => onVerdict(comment.id, 'rejected')}
          >
            <IconBan size={16} /> Confirm spam
          </Button>
        </div>
      </CardContent>
    </Card>
  )
}

function Moderation() {
  const [tab, setTab] = useState('pending')
  const [items, setItems] = useState(QUEUE.map(q => ({ ...q, verdict: null })))

  const handleVerdict = (id, verdict) => {
    setItems(prev => prev.map(item => item.id === id ? { ...item, verdict } : item))
  }

  const pending = items.filter(i => !i.verdict)
  const approved = items.filter(i => i.verdict === 'approved')
  const rejected = items.filter(i => i.verdict === 'rejected')

  const displayed = tab === 'pending' ? pending : tab === 'approved' ? approved : rejected

  const tabs = [
    { key: 'pending', label: 'Pending', count: pending.length, countColor: 'bg-amber-100 text-amber-800' },
    { key: 'approved', label: 'Approved', count: approved.length, countColor: 'bg-emerald-100 text-emerald-800' },
    { key: 'rejected', label: 'Rejected', count: rejected.length, countColor: 'bg-red-100 text-red-800' },
  ]

  return (
    <div className="space-y-4">
      <div>
        <h1 className="text-2xl font-semibold">Review queue</h1>
        <p className="text-sm text-muted-foreground mt-0.5">Comments with borderline scores that need your decision.</p>
      </div>

      {/* Tabs */}
      <div className="flex gap-2">
        {tabs.map(t => (
          <button
            key={t.key}
            onClick={() => setTab(t.key)}
            className={`flex items-center gap-2 px-4 py-2 rounded-lg text-sm font-medium transition-colors ${
              tab === t.key ? 'bg-primary text-primary-foreground' : 'bg-muted text-muted-foreground hover:bg-muted/80'
            }`}
          >
            {t.label}
            <span className={`text-xs px-2 py-0.5 rounded-full ${tab === t.key ? 'bg-primary-foreground/20 text-primary-foreground' : t.countColor}`}>
              {t.count}
            </span>
          </button>
        ))}
      </div>

      {/* Cards */}
      {displayed.length > 0 ? (
        <div className="grid grid-cols-1 lg:grid-cols-2 gap-4">
          {displayed.map(c => (
            tab === 'pending'
              ? <ModerationCard key={c.id} comment={c} onVerdict={handleVerdict} />
              : (
                <Card key={c.id} className="opacity-70">
                  <CardContent className="pt-5">
                    <div className="flex items-center gap-3 mb-3">
                      <div className={`size-8 rounded-full flex items-center justify-center text-xs font-medium ${c.avatarColor}`}>{c.initials}</div>
                      <div>
                        <p className="text-sm font-medium">{c.username}</p>
                        <p className="text-xs text-muted-foreground">Score {c.score.toFixed(2)}</p>
                      </div>
                      <span className={`ml-auto text-xs px-2 py-0.5 rounded-full font-medium ${c.verdict === 'approved' ? 'bg-emerald-100 text-emerald-800' : 'bg-red-100 text-red-800'}`}>
                        {c.verdict === 'approved' ? 'Not spam' : 'Confirmed spam'}
                      </span>
                    </div>
                    <p className="text-sm text-muted-foreground">"{c.text}"</p>
                  </CardContent>
                </Card>
              )
          ))}
        </div>
      ) : (
        <div className="text-center py-20 text-muted-foreground">
          <IconCircleCheck size={40} className="mx-auto mb-3 text-emerald-500 opacity-50" />
          <p className="font-medium">
            {tab === 'pending' ? 'Queue is clear!' : `No ${tab} items yet.`}
          </p>
          {tab === 'pending' && <p className="text-sm mt-1">All borderline comments have been reviewed.</p>}
        </div>
      )}
    </div>
  )
}

export default Moderation
