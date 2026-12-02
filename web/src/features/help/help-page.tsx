import { CheckIcon, CopyIcon, InfoIcon, SearchIcon } from "lucide-react";
import { Fragment, useEffect, useMemo, useState } from "react";
import { Link, useLocation } from "react-router";
import { PageHeader } from "@/components/page-header";
import { Alert, AlertDescription, AlertTitle } from "@/components/ui/alert";
import { Button } from "@/components/ui/button";
import {
  Card,
  CardContent,
  CardDescription,
  CardHeader,
  CardTitle,
} from "@/components/ui/card";
import { Input } from "@/components/ui/input";
import {
  Table,
  TableBody,
  TableCell,
  TableHead,
  TableHeader,
  TableRow,
} from "@/components/ui/table";
import { MarketingLayout } from "@/features/marketing/marketing-layout";
import { searchableText, topics, type Block, type Topic } from "./help-topics";

const searchIndex = topics.map((topic) => ({
  topic,
  text: searchableText(topic),
}));

/** `back-ticked` parts are shown as code. */
function Rich({ text }: { text: string }) {
  return text.split("`").map((part, index) =>
    index % 2 === 1 ? (
      <code
        key={index}
        className="rounded bg-muted px-1.5 py-0.5 font-mono text-[0.85em] break-words"
      >
        {part}
      </code>
    ) : (
      <Fragment key={index}>{part}</Fragment>
    ),
  );
}

function CodeBlock({ title, text }: { title: string; text: string }) {
  const [result, setResult] = useState<"copied" | "failed">();

  return (
    <div className="grid gap-1.5">
      <div className="flex items-center justify-between gap-2">
        <span className="text-sm font-medium">
          <Rich text={title} />
        </span>
        <Button
          variant="outline"
          size="sm"
          aria-label={`Copy: ${title}`}
          onClick={() =>
            void navigator.clipboard.writeText(text).then(
              () => setResult("copied"),
              () => setResult("failed"),
            )
          }
        >
          {result === "copied" ? <CheckIcon /> : <CopyIcon />}
          {result === "copied" ? "Copied" : "Copy"}
        </Button>
      </div>
      <pre className="overflow-x-auto rounded-lg border bg-muted/50 p-3 text-sm">
        <code>{text}</code>
      </pre>
      {result === "failed" && (
        <p role="alert" className="text-sm text-destructive">
          Couldn't copy it. Select the text and copy it yourself.
        </p>
      )}
    </div>
  );
}

function BlockView({ block }: { block: Block }) {
  switch (block.kind) {
    case "heading":
      return (
        <h3 className="mt-3 text-base font-semibold tracking-tight">
          {block.text}
        </h3>
      );
    case "text":
      return (
        <p className="max-w-3xl leading-relaxed">
          <Rich text={block.text} />
        </p>
      );
    case "steps":
    case "list": {
      const List = block.kind === "steps" ? "ol" : "ul";

      return (
        <div className="grid max-w-3xl gap-2">
          {block.title && <h4 className="text-sm font-medium">{block.title}</h4>}
          <List
            className={`grid gap-1.5 pl-5 leading-relaxed ${block.kind === "steps" ? "list-decimal" : "list-disc"}`}
          >
            {block.items.map((item) => (
              <li key={item} className="pl-1">
                <Rich text={item} />
              </li>
            ))}
          </List>
        </div>
      );
    }
    case "code":
      return <CodeBlock title={block.title} text={block.text} />;
    case "note":
      return (
        <Alert className="max-w-3xl">
          <InfoIcon />
          <AlertTitle>{block.title}</AlertTitle>
          <AlertDescription>
            <Rich text={block.text} />
          </AlertDescription>
        </Alert>
      );
    case "table":
      return (
        <Table>
          <TableHeader>
            <TableRow>
              {block.head.map((head, index) => (
                <TableHead key={index}>{head}</TableHead>
              ))}
            </TableRow>
          </TableHeader>
          <TableBody>
            {block.rows.map((row) => (
              <TableRow key={row[0]}>
                {row.map((cell, index) => (
                  <TableCell
                    key={index}
                    className={`align-top whitespace-normal ${index === 0 ? "font-medium" : ""}`}
                  >
                    <Rich text={cell} />
                  </TableCell>
                ))}
              </TableRow>
            ))}
          </TableBody>
        </Table>
      );
    case "faq":
      return (
        <div className="grid max-w-3xl gap-2">
          {block.items.map((item) => (
            <details
              key={item.q}
              className="group rounded-lg border px-4 py-3 open:bg-muted/30"
            >
              <summary className="cursor-pointer font-medium">
                <Rich text={item.q} />
              </summary>
              <p className="mt-2 leading-relaxed text-muted-foreground">
                <Rich text={item.a} />
              </p>
            </details>
          ))}
        </div>
      );
  }
}

function TopicCard({ topic }: { topic: Topic }) {
  const Icon = topic.icon;

  return (
    // The offset keeps the title clear of the sticky header after a jump.
    <Card id={topic.id} className="scroll-mt-20">
      <CardHeader>
        <CardTitle className="flex items-center gap-2.5">
          <span
            aria-hidden="true"
            className="flex size-8 shrink-0 items-center justify-center rounded-lg bg-primary/10 text-primary dark:bg-primary/25 dark:text-indigo-200"
          >
            <Icon className="size-4" />
          </span>
          <h2>{topic.title}</h2>
        </CardTitle>
        <CardDescription>{topic.summary}</CardDescription>
      </CardHeader>
      <CardContent className="grid gap-4">
        {topic.blocks.map((block, index) => (
          <BlockView key={index} block={block} />
        ))}
        {topic.open && (
          <div className="flex flex-wrap gap-2 border-t pt-4">
            {topic.open.map(({ to, label }) => (
              <Button key={to} asChild variant="outline" size="sm">
                <Link to={to}>{label}</Link>
              </Button>
            ))}
          </div>
        )}
      </CardContent>
    </Card>
  );
}

function Manual() {
  const [query, setQuery] = useState("");
  const { hash } = useLocation();

  const shown = useMemo(() => {
    const words = query.toLowerCase().split(/\s+/).filter(Boolean);

    return searchIndex
      .filter(({ text }) => words.every((word) => text.includes(word)))
      .map(({ topic }) => topic);
  }, [query]);

  // A link such as /app/help#heartbeat opens at its topic.
  useEffect(() => {
    if (hash) document.getElementById(hash.slice(1))?.scrollIntoView();
  }, [hash]);

  return (
    <div className="grid items-start gap-6 lg:grid-cols-[15rem_minmax(0,1fr)]">
      <aside className="grid gap-3 lg:sticky lg:top-20">
        <div className="relative">
          <SearchIcon
            aria-hidden="true"
            className="pointer-events-none absolute top-1/2 left-2.5 size-4 -translate-y-1/2 text-muted-foreground"
          />
          <Input
            type="search"
            aria-label="Search the manual"
            placeholder="Search the manual"
            className="pl-8"
            value={query}
            onChange={(event) => setQuery(event.target.value)}
          />
        </div>
        <nav aria-label="Topics">
          <ul className="flex flex-wrap gap-2 lg:grid lg:gap-0.5">
            {shown.map((topic) => (
              <li key={topic.id}>
                <Link
                  to={{ hash: `#${topic.id}` }}
                  className="block rounded-lg border px-2.5 py-1.5 text-sm transition-colors hover:bg-muted lg:border-0"
                >
                  {topic.title}
                </Link>
              </li>
            ))}
          </ul>
        </nav>
      </aside>

      <div className="grid min-w-0 gap-6">
        {shown.length === 0 && (
          <p role="status" className="text-muted-foreground">
            Nothing matches "{query}". Try fewer or different words.
          </p>
        )}
        {shown.map((topic) => (
          <TopicCard key={topic.id} topic={topic} />
        ))}
      </div>
    </div>
  );
}

const title = "User manual";
const description = "How to set up and use PingWatch, step by step.";

/** Inside the app, beside the sidebar. */
export function HelpPage() {
  return (
    <>
      <PageHeader title={title} description={description} />
      <Manual />
    </>
  );
}

/** For people who haven't signed in yet. */
export function PublicHelpPage() {
  return (
    <MarketingLayout>
      <div className="mx-auto grid max-w-7xl gap-6">
        <PageHeader title={title} description={description} />
        <Manual />
      </div>
    </MarketingLayout>
  );
}
