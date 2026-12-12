import React, { useState } from 'react'
import { Card, CardContent, CardHeader, CardTitle } from '@/components/ui/card'
import { Button } from '@/components/ui/button'
import { BarChart, Bar, LineChart, Line, XAxis, YAxis, Tooltip, ResponsiveContainer, Cell, PieChart, Pie, Legend } from 'recharts'
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from '@/components/ui/table'

const volumeData = [
  { date: 'May 25', comments: 310, spam: 24 }, { date: 'May 26', comments: 480, spam: 38 },
  { date: 'May 27', comments: 390, spam: 27 }, { date: 'May 28', comments: 620, spam: 51 },
  { date: 'May 29', comments: 540, spam: 40 }, { date: 'May 30', comments: 710, spam: 58 },
  { date: 'May 31', comments: 850, spam: 96 },
]

const labelData = [
  { name: 'Positive', value: 68, color: '#10b981' },
  { name: 'Question', value: 45, color: '#3b82f6' },
  { name: 'Neutral', value: 28, color: '#94a3b8' },
  { name: 'Negative', value: 18, color: '#f59e0b' },
  { name: 'Abusive', value: 8, color: '#ef4444' },
]

const languageData = [
  { language: 'English', count: 720 }, { language: 'Hindi', count: 280 },
  { language: 'Spanish', count: 140 }, { language: 'Tamil', count: 80 },
  { language: 'Other', count: 50 },
]

const topPosts = [
  { post: 'Morning routine reel', comments: 312, spamPct: '9.2%', sentiment: 'Positive', sentColor: 'bg-emerald-100 text-emerald-800' },
  { post: 'Outfit of the day', comments: 280, spamPct: '6.1%', sentiment: 'Positive', sentColor: 'bg-emerald-100 text-emerald-800' },
  { post: 'Skincare product review', comments: 248, spamPct: '5.4%', sentiment: 'Mixed', sentColor: 'bg-blue-100 text-blue-800' },
  { post: 'Weekend vlog', comments: 196, spamPct: '4.8%', sentiment: 'Positive', sentColor: 'bg-emerald-100 text-emerald-800' },
  { post: 'Recipe tutorial', comments: 148, spamPct: '3.2%', sentiment: 'Positive', sentColor: 'bg-emerald-100 text-emerald-800' },
]

const ranges = ['Last 7 days', 'Last 30 days', 'Last 90 days']

function Analysis() {
  const [range, setRange] = useState('Last 7 days')

  return (
    <div className="space-y-6">
      <div className="flex items-center justify-between">
        <div>
          <h1 className="text-2xl font-semibold">Analytics</h1>
          <p className="text-sm text-muted-foreground mt-0.5">Trends and insights across your comments.</p>
        </div>
        <div className="flex gap-2">
          {ranges.map(r => (
            <Button key={r} size="sm" variant={range === r ? 'default' : 'outline'} onClick={() => setRange(r)}>
              {r}
            </Button>
          ))}
        </div>
      </div>

      {/* Volume + Spam trend */}
      <div className="grid grid-cols-1 lg:grid-cols-2 gap-4">
        <Card>
          <CardHeader className="pb-2">
            <CardTitle className="text-sm font-medium text-muted-foreground">Comment volume</CardTitle>
          </CardHeader>
          <CardContent>
            <ResponsiveContainer width="100%" height={180}>
              <BarChart data={volumeData} barSize={20}>
                <XAxis dataKey="date" tick={{ fontSize: 11, fill: 'hsl(var(--muted-foreground))' }} axisLine={false} tickLine={false} />
                <Tooltip contentStyle={{ fontSize: 12, borderRadius: 8 }} />
                <Bar dataKey="comments" radius={[3, 3, 0, 0]} fill="hsl(var(--primary)/0.8)" />
              </BarChart>
            </ResponsiveContainer>
          </CardContent>
        </Card>

        <Card>
          <CardHeader className="pb-2">
            <CardTitle className="text-sm font-medium text-muted-foreground">Spam blocked per day</CardTitle>
          </CardHeader>
          <CardContent>
            <ResponsiveContainer width="100%" height={180}>
              <LineChart data={volumeData}>
                <XAxis dataKey="date" tick={{ fontSize: 11, fill: 'hsl(var(--muted-foreground))' }} axisLine={false} tickLine={false} />
                <Tooltip contentStyle={{ fontSize: 12, borderRadius: 8 }} />
                <Line type="monotone" dataKey="spam" stroke="#ef4444" strokeWidth={2} dot={{ r: 3, fill: '#ef4444' }} />
              </LineChart>
            </ResponsiveContainer>
          </CardContent>
        </Card>
      </div>

      {/* Labels + Languages */}
      <div className="grid grid-cols-1 lg:grid-cols-2 gap-4">
        <Card>
          <CardHeader className="pb-2">
            <CardTitle className="text-sm font-medium text-muted-foreground">Content label distribution</CardTitle>
          </CardHeader>
          <CardContent>
            <ResponsiveContainer width="100%" height={200}>
              <PieChart>
                <Pie data={labelData} cx="50%" cy="50%" innerRadius={50} outerRadius={80} dataKey="value" paddingAngle={3}>
                  {labelData.map((entry, i) => <Cell key={i} fill={entry.color} />)}
                </Pie>
                <Tooltip contentStyle={{ fontSize: 12, borderRadius: 8 }} />
                <Legend iconType="circle" iconSize={10} wrapperStyle={{ fontSize: 12 }} />
              </PieChart>
            </ResponsiveContainer>
          </CardContent>
        </Card>

        <Card>
          <CardHeader className="pb-2">
            <CardTitle className="text-sm font-medium text-muted-foreground">Language breakdown</CardTitle>
          </CardHeader>
          <CardContent>
            <div className="space-y-3 pt-1">
              {languageData.map((l) => {
                const max = languageData[0].count
                return (
                  <div key={l.language} className="space-y-1">
                    <div className="flex justify-between text-sm">
                      <span className="text-muted-foreground">{l.language}</span>
                      <span className="font-medium">{l.count}</span>
                    </div>
                    <div className="h-2 rounded-full bg-muted overflow-hidden">
                      <div className="h-full rounded-full bg-primary/70" style={{ width: `${(l.count / max) * 100}%` }} />
                    </div>
                  </div>
                )
              })}
            </div>
          </CardContent>
        </Card>
      </div>

      {/* Top posts */}
      <Card>
        <CardHeader className="pb-2">
          <CardTitle className="text-sm font-medium text-muted-foreground">Posts by comment volume — top 5</CardTitle>
        </CardHeader>
        <CardContent className="p-0">
          <Table>
            <TableHeader>
              <TableRow>
                <TableHead>Post</TableHead>
                <TableHead className="w-[120px]">Comments</TableHead>
                <TableHead className="w-[100px]">Spam %</TableHead>
                <TableHead className="w-[110px]">Sentiment</TableHead>
              </TableRow>
            </TableHeader>
            <TableBody>
              {topPosts.map((p, i) => (
                <TableRow key={i}>
                  <TableCell className="text-sm">{p.post}</TableCell>
                  <TableCell className="font-medium">{p.comments}</TableCell>
                  <TableCell className="text-sm text-amber-600">{p.spamPct}</TableCell>
                  <TableCell><span className={`text-xs px-2 py-0.5 rounded-full font-medium ${p.sentColor}`}>{p.sentiment}</span></TableCell>
                </TableRow>
              ))}
            </TableBody>
          </Table>
        </CardContent>
      </Card>
    </div>
  )
}

export default Analysis
