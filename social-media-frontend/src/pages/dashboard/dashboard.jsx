import React, { useEffect, useState } from 'react'
import { Card, CardContent, CardHeader, CardTitle } from '@/components/ui/card'
import { Badge } from '@/components/ui/badge'
import { IconMessage, IconShieldOff, IconClock, IconMoodSmile, IconTrendingUp, IconTrendingDown } from '@tabler/icons-react'
import { BarChart, Bar, XAxis, ResponsiveContainer, Tooltip, Cell } from 'recharts'
import { useAuth } from '@/context/useAuthContext'

const volumeData = [
  { day: 'Mon', count: 320 }, { day: 'Tue', count: 480 }, { day: 'Wed', count: 390 },
  { day: 'Thu', count: 620 }, { day: 'Fri', count: 540 }, { day: 'Sat', count: 710 }, { day: 'Sun', count: 850 },
]

const sentimentData = [
  { label: 'Positive', value: 68, color: 'bg-emerald-500' },
  { label: 'Neutral', value: 18, color: 'bg-blue-400' },
  { label: 'Negative', value: 9, color: 'bg-amber-500' },
  { label: 'Abusive', value: 5, color: 'bg-red-500' },
]

const recentComments = [
  { initials: 'SK', name: '@sunny.k', text: 'Love this so much!! Where did you get that dress?', label: 'Question', score: 0.02, labelColor: 'bg-blue-100 text-blue-800' },
  { initials: 'MR', name: '@mk_rapid', text: 'Follow me follow me follow me link in bio', label: 'Spam', score: 0.94, labelColor: 'bg-red-100 text-red-800', avatarColor: 'bg-amber-100 text-amber-800' },
  { initials: 'JP', name: '@j.patel', text: 'This recipe looks amazing, definitely trying it!', label: 'Positive', score: 0.07, labelColor: 'bg-emerald-100 text-emerald-800', avatarColor: 'bg-emerald-100 text-emerald-800' },
  { initials: 'LK', name: '@lakshmi.k', text: 'Can you share the product link please?', label: 'Question', score: 0.12, labelColor: 'bg-blue-100 text-blue-800', avatarColor: 'bg-purple-100 text-purple-800' },
]

function StatCard({ title, value, subtitle, icon: Icon, trend, trendUp }) {
  const [comments,setComments] = useState([]);
  const [sentiment,setSentiment] = useState({positive:0,neutral:0,negative:0,abusive:0});
  const [loading,setLoading] = useState(false);
  const [commentVolume,setCommentVolume] = useState([]);

  const { currentUser } = useAuth();

  useEffect(() => {

  },[])

  return (
    <Card>
      <CardContent className="pt-6">
        <div className="flex items-start justify-between">
          <div>
            <p className="text-sm text-muted-foreground">{title}</p>
            <p className="text-2xl font-semibold mt-1">{value}</p>
            {subtitle && (
              <p className={`text-xs mt-1 flex items-center gap-1 ${trendUp ? 'text-emerald-600' : 'text-muted-foreground'}`}>
                {trendUp !== undefined && (trendUp ? <IconTrendingUp size={12} /> : <IconTrendingDown size={12} />)}
                {subtitle}
              </p>
            )}
          </div>
          <div className="p-2 rounded-lg bg-muted">
            <Icon size={20} className="text-muted-foreground" />
          </div>
        </div>
      </CardContent>
    </Card>
  )
}

function ScoreBadge({ score }) {
  const color = score >= 0.8 ? 'bg-red-100 text-red-700' : score >= 0.4 ? 'bg-amber-100 text-amber-700' : 'bg-emerald-100 text-emerald-700'
  return <span className={`text-xs px-2 py-0.5 rounded-full font-medium ${color}`}>{score.toFixed(2)}</span>
}

function Dashboard() {
  const { currentUser } = useAuth()
  const name = currentUser?.creatorName?.split(' ')[0] || 'there'

  const hour = new Date().getHours()
  const greeting = hour < 12 ? 'Good morning' : hour < 18 ? 'Good afternoon' : 'Good evening'

  return (
    <div className="space-y-6">
      <div>
        <h1 className="text-2xl font-semibold">{greeting}, {name}</h1>
        <p className="text-muted-foreground text-sm mt-1">Here's what's happening with your comments today.</p>
      </div>

      {/* Stat Cards */}
      <div className="grid grid-cols-2 lg:grid-cols-4 gap-4">
        <StatCard title="Comments today" value="1,284" subtitle="+18% vs yesterday" icon={IconMessage} trendUp={true} />
        <StatCard title="Spam blocked" value="96" subtitle="7.5% of total" icon={IconShieldOff} />
        <StatCard title="Needs review" value="23" subtitle="in queue" icon={IconClock} />
        <StatCard title="Positive sentiment" value="68%" subtitle="+4% this week" icon={IconMoodSmile} trendUp={true} />
      </div>

      <div className="grid grid-cols-1 lg:grid-cols-3 gap-4">
        {/* Volume Chart */}
        <Card className="lg:col-span-2">
          <CardHeader className="pb-2">
            <CardTitle className="text-sm font-medium text-muted-foreground">Comment volume — last 7 days</CardTitle>
          </CardHeader>
          <CardContent>
            <ResponsiveContainer width="100%" height={160}>
              <BarChart data={volumeData} barSize={28}>
                <XAxis dataKey="day" axisLine={false} tickLine={false} tick={{ fontSize: 11, fill: 'hsl(var(--muted-foreground))' }} />
                <Tooltip
                  contentStyle={{ fontSize: 12, borderRadius: 8, border: '1px solid hsl(var(--border))' }}
                  cursor={{ fill: 'hsl(var(--muted))' }}
                />
                <Bar dataKey="count" radius={[4, 4, 0, 0]}>
                  {volumeData.map((entry, i) => (
                    <Cell key={i} fill={i === volumeData.length - 1 ? 'hsl(var(--primary))' : 'hsl(var(--muted-foreground)/0.3)'} />
                  ))}
                </Bar>
              </BarChart>
            </ResponsiveContainer>
          </CardContent>
        </Card>

        {/* Sentiment */}
        <Card>
          <CardHeader className="pb-2">
            <CardTitle className="text-sm font-medium text-muted-foreground">Sentiment breakdown</CardTitle>
          </CardHeader>
          <CardContent className="space-y-3">
            {sentimentData.map((s) => (
              <div key={s.label} className="space-y-1">
                <div className="flex justify-between text-xs">
                  <span className="text-muted-foreground">{s.label}</span>
                  <span className="font-medium">{s.value}%</span>
                </div>
                <div className="h-1.5 rounded-full bg-muted overflow-hidden">
                  <div className={`h-full rounded-full ${s.color}`} style={{ width: `${s.value}%` }} />
                </div>
              </div>
            ))}
          </CardContent>
        </Card>
      </div>

      {/* Recent Comments */}
      <Card>
        <CardHeader className="pb-2">
          <CardTitle className="text-sm font-medium text-muted-foreground">Recent comments</CardTitle>
        </CardHeader>
        <CardContent>
          <div className="divide-y">
            {recentComments.map((c, i) => (
              <div key={i} className="flex items-start gap-3 py-3">
                <div className={`size-8 rounded-full flex items-center justify-center text-xs font-medium flex-shrink-0 ${c.avatarColor || 'bg-blue-100 text-blue-800'}`}>
                  {c.initials}
                </div>
                <div className="flex-1 min-w-0">
                  <p className="text-sm font-medium">{c.name}</p>
                  <p className="text-sm text-muted-foreground truncate">{c.text}</p>
                  <div className="flex items-center gap-2 mt-1">
                    <span className={`text-xs px-2 py-0.5 rounded-full font-medium ${c.labelColor}`}>{c.label}</span>
                    <ScoreBadge score={c.score} />
                  </div>
                </div>
              </div>
            ))}
          </div>
        </CardContent>
      </Card>
    </div>
  )
}

export default Dashboard
