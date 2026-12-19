import { Fragment, useEffect, useMemo, useState } from "react";
import { useSearchParams } from "react-router";
import { toast } from "sonner";
import { ArrowDown, ArrowUp, ArrowUpDown, ChevronDown, ChevronRight, Search, SearchX } from "lucide-react";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import { Label } from "@/components/ui/label";
import { NativeSelect } from "@/components/ui/native-select";
import { Card } from "@/components/ui/card";
import { DegradedBadge, PageHeader, Pagination, SpamBadge, StatusBadge } from "@/components/common/page";
import { EmptyState, ErrorState, ListSkeleton, NoCommentsYet } from "@/components/common/states";
import { CommentDetail } from "@/components/common/comment-detail";
import { DecisionButtons } from "@/components/common/decision-buttons";
import { useAnalyticsOverview, useCommentDecision, useComments } from "@/hooks/use-comment-data";
import { usePendingGuard } from "@/hooks/use-pending-guard";
import { dateRangeToIso, formatDateTime } from "@/lib/format";

const COMMENTS_PAGE_SIZE = 20;
const SEARCH_DEBOUNCE_MS = 300;
const FILTER_KEYS = ["search", "isSpam", "status", "language", "label", "from", "to"];

/** Reads the URL into API params (invalid values are dropped rather than sent). */
function paramsFromUrl(sp) {
  const page = Math.max(1, Number.parseInt(sp.get("page") ?? "1", 10) || 1);
  const sort = sp.get("sort") === "spamScore" ? "spamScore" : "createdAt";
  const order = sp.get("order") === "asc" ? "asc" : "desc";
  const isSpam = ["true", "false"].includes(sp.get("isSpam")) ? sp.get("isSpam") : undefined;
  const status = ["pending", "approved", "rejected"].includes(sp.get("status")) ? sp.get("status") : undefined;
  const rawFrom = sp.get("from") || undefined;
  const rawTo = sp.get("to") || undefined;
  // An inverted range would be a 400; it's shown as a form error instead and not sent.
  const inverted = rawFrom && rawTo && rawFrom > rawTo;
  const { from, to } = inverted ? {} : dateRangeToIso(rawFrom, rawTo);
  return {
    page,
    pageSize: COMMENTS_PAGE_SIZE,
    search: sp.get("search")?.trim() || undefined,
    isSpam,
    status,
    language: sp.get("language") || undefined,
    label: sp.get("label") || undefined,
    from,
    to,
    sort,
    order,
  };
}

/** Comments: server-side paging, search, filters, sort; expandable detail; approve/reject. State lives in the URL. */
export default function CommentsPage() {
  const [sp, setSp] = useSearchParams();
  const params = useMemo(() => paramsFromUrl(sp), [sp]);
  const query = useComments(params);
  const facets = useAnalyticsOverview();
  const decision = useCommentDecision();
  const guard = usePendingGuard();
  const [expanded, setExpanded] = useState(null);
  const [searchText, setSearchText] = useState(sp.get("search") ?? "");

  /** Updates URL params; any filter change resets to page 1. */
  const update = (changes, { resetPage = true } = {}) => {
    setSp(
      (prev) => {
        const next = new URLSearchParams(prev);
        for (const [k, v] of Object.entries(changes)) {
          if (v === undefined || v === null || v === "") next.delete(k);
          else next.set(k, String(v));
        }
        if (resetPage) next.delete("page");
        return next;
      },
      { replace: true },
    );
  };

  useEffect(() => {
    const current = sp.get("search") ?? "";
    if (searchText.trim() === current) return undefined;
    const t = setTimeout(() => update({ search: searchText.trim() }), SEARCH_DEBOUNCE_MS);
    return () => clearTimeout(t);
    // eslint-disable-next-line react-hooks/exhaustive-deps -- only the typed text should restart the debounce
  }, [searchText]);

  const toggleSort = (column) => {
    if (params.sort === column) update({ sort: column, order: params.order === "desc" ? "asc" : "desc" });
    else update({ sort: column, order: "desc" });
  };

  const decide = (comment, d) =>
    guard.run(comment.commentId, async () => {
      try {
        await decision.mutateAsync({ commentId: comment.commentId, decision: d });
        toast.success(d === "approve" ? "Comment approved" : "Comment rejected");
      } catch (err) {
        toast.error(err?.message ?? "Couldn't save the decision", { description: err?.traceId && `Trace ID: ${err.traceId}` });
      }
    });

  const hasFilters = FILTER_KEYS.some((k) => sp.get(k));
  const dateError =
    sp.get("from") && sp.get("to") && sp.get("from") > sp.get("to") ? "The start date must be on or before the end date." : null;
  const data = query.data;

  return (
    <>
      <PageHeader title="Comments" description="Every comment the pipeline processed for your account." />

      <Card className="p-4">
        <form role="search" className="grid gap-3 sm:grid-cols-2 lg:grid-cols-4" onSubmit={(e) => e.preventDefault()}>
          <div className="grid gap-1.5 sm:col-span-2">
            <Label htmlFor="comment-search">Search</Label>
            <div className="relative">
              <Search className="pointer-events-none absolute top-1/2 left-2.5 size-4 -translate-y-1/2 text-muted-foreground" aria-hidden="true" />
              <Input
                id="comment-search"
                type="search"
                className="pl-8"
                maxLength={200}
                placeholder="Text or username"
                value={searchText}
                onChange={(e) => setSearchText(e.target.value)}
              />
            </div>
          </div>
          <FilterSelect label="Spam" value={sp.get("isSpam") ?? ""} onChange={(v) => update({ isSpam: v })}>
            <option value="">All</option>
            <option value="true">Spam</option>
            <option value="false">Not spam</option>
          </FilterSelect>
          <FilterSelect label="Status" value={sp.get("status") ?? ""} onChange={(v) => update({ status: v })}>
            <option value="">All</option>
            <option value="pending">Pending</option>
            <option value="approved">Approved</option>
            <option value="rejected">Rejected</option>
          </FilterSelect>
          <FilterSelect label="Language" value={sp.get("language") ?? ""} onChange={(v) => update({ language: v })}>
            <option value="">All</option>
            {withCurrent(facets.data?.languages?.map((l) => l.code), sp.get("language")).map((code) => (
              <option key={code} value={code}>
                {code}
              </option>
            ))}
          </FilterSelect>
          <FilterSelect label="Label" value={sp.get("label") ?? ""} onChange={(v) => update({ label: v })}>
            <option value="">All</option>
            {withCurrent(facets.data?.labels?.map((l) => l.label), sp.get("label")).map((label) => (
              <option key={label} value={label}>
                {label}
              </option>
            ))}
          </FilterSelect>
          <div className="grid gap-1.5">
            <Label htmlFor="comment-from">From</Label>
            <Input id="comment-from" type="date" value={sp.get("from") ?? ""} onChange={(e) => update({ from: e.target.value })} aria-invalid={dateError ? true : undefined} />
          </div>
          <div className="grid gap-1.5">
            <Label htmlFor="comment-to">To</Label>
            <Input id="comment-to" type="date" value={sp.get("to") ?? ""} onChange={(e) => update({ to: e.target.value })} aria-invalid={dateError ? true : undefined} />
          </div>
          <div className="flex items-end sm:col-span-2 lg:col-span-4">
            {dateError && <p role="alert" className="mr-auto text-xs text-destructive">{dateError}</p>}
            <Button
              type="button"
              variant="ghost"
              className="ml-auto"
              disabled={!hasFilters}
              onClick={() => {
                setSearchText("");
                update(Object.fromEntries(FILTER_KEYS.map((k) => [k, ""])));
              }}
            >
              Clear filters
            </Button>
          </div>
        </form>
      </Card>

      {query.isPending ? (
        <ListSkeleton label="Loading comments" />
      ) : query.isError ? (
        <ErrorState error={query.error} onRetry={query.refetch} title="Couldn't load comments" />
      ) : data.items.length === 0 ? (
        hasFilters ? (
          <EmptyState icon={SearchX} title="No comments match these filters" description="Try widening the date range or clearing filters." />
        ) : (
          <NoCommentsYet />
        )
      ) : (
        <Card className="gap-0 py-0">
          <div className="overflow-x-auto">
            <table className="w-full text-sm" aria-busy={query.isFetching}>
              <caption className="sr-only">Comments, sorted by {params.sort === "spamScore" ? "spam score" : "date"} {params.order === "asc" ? "ascending" : "descending"}</caption>
              <thead className="border-b bg-muted/40 text-left text-xs text-muted-foreground">
                <tr>
                  <th scope="col" className="w-10 px-3 py-2"><span className="sr-only">Details</span></th>
                  <th scope="col" className="px-3 py-2 font-medium">Comment</th>
                  <SortHeader label="Created" column="createdAt" params={params} onSort={toggleSort} />
                  <SortHeader label="Spam score" column="spamScore" params={params} onSort={toggleSort} />
                  <th scope="col" className="px-3 py-2 font-medium">Language</th>
                  <th scope="col" className="px-3 py-2 font-medium">Label</th>
                  <th scope="col" className="px-3 py-2 font-medium">Status</th>
                  <th scope="col" className="px-3 py-2 font-medium"><span className="sr-only">Actions</span></th>
                </tr>
              </thead>
              <tbody>
                {data.items.map((c) => {
                  const open = expanded === c.commentId;
                  const detailId = `comment-detail-${c.commentId}`;
                  return (
                    <Fragment key={c.commentId}>
                      <tr className="border-b align-top last:border-0 hover:bg-muted/30">
                        <td className="px-3 py-3">
                          <Button
                            variant="ghost"
                            size="icon-sm"
                            aria-expanded={open}
                            aria-controls={open ? detailId : undefined}
                            aria-label={`${open ? "Hide" : "Show"} details for comment by ${c.username}`}
                            onClick={() => setExpanded(open ? null : c.commentId)}
                          >
                            {open ? <ChevronDown /> : <ChevronRight />}
                          </Button>
                        </td>
                        <td className="max-w-md px-3 py-3">
                          <p className="font-medium">@{c.username}</p>
                          <p className="line-clamp-2 text-muted-foreground">{c.text}</p>
                          {c.degraded && <div className="mt-1"><DegradedBadge /></div>}
                        </td>
                        <td className="px-3 py-3 whitespace-nowrap text-muted-foreground">{formatDateTime(c.createdAt)}</td>
                        <td className="px-3 py-3"><SpamBadge isSpam={c.isSpam} score={c.spamScore} /></td>
                        <td className="px-3 py-3">{c.language}</td>
                        <td className="px-3 py-3">{c.contentLabel}</td>
                        <td className="px-3 py-3"><StatusBadge status={c.moderationStatus} /></td>
                        <td className="px-3 py-3">
                          <DecisionButtons
                            status={c.moderationStatus}
                            pending={guard.isPending(c.commentId)}
                            subject={`comment by ${c.username}`}
                            onDecide={(d) => decide(c, d)}
                          />
                        </td>
                      </tr>
                      {open && (
                        <tr id={detailId} className="border-b bg-muted/20">
                          <td colSpan={8} className="px-6 py-4">
                            <CommentDetail commentId={c.commentId} />
                          </td>
                        </tr>
                      )}
                    </Fragment>
                  );
                })}
              </tbody>
            </table>
          </div>
          <div className="border-t p-3">
            <Pagination
              page={data.page}
              totalPages={data.totalPages}
              totalCount={data.totalCount}
              disabled={query.isFetching}
              onPageChange={(p) => update({ page: p }, { resetPage: false })}
            />
          </div>
        </Card>
      )}
    </>
  );
}

/** Keeps a URL-selected option visible even if the facet list doesn't include it. */
function withCurrent(options = [], current) {
  return current && !options.includes(current) ? [current, ...options] : options;
}

function FilterSelect({ label, value, onChange, children }) {
  const id = `filter-${label.toLowerCase()}`;
  return (
    <div className="grid gap-1.5">
      <Label htmlFor={id}>{label}</Label>
      <NativeSelect id={id} value={value} onChange={(e) => onChange(e.target.value)}>
        {children}
      </NativeSelect>
    </div>
  );
}

function SortHeader({ label, column, params, onSort }) {
  const active = params.sort === column;
  const Icon = !active ? ArrowUpDown : params.order === "asc" ? ArrowUp : ArrowDown;
  return (
    <th
      scope="col"
      className="px-3 py-2 font-medium"
      aria-sort={active ? (params.order === "asc" ? "ascending" : "descending") : "none"}
    >
      <button
        type="button"
        className="inline-flex items-center gap-1 rounded hover:text-foreground focus-visible:ring-3 focus-visible:ring-ring/50 focus-visible:outline-none"
        onClick={() => onSort(column)}
      >
        {label} <Icon className="size-3.5" aria-hidden="true" />
      </button>
    </th>
  );
}
