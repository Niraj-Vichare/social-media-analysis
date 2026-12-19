import { Link } from "react-router";
import { FileQuestion } from "lucide-react";
import { buttonVariants } from "@/components/ui/button";
import { EmptyState } from "@/components/common/states";

/** 404 inside the app shell. */
export default function NotFoundPage() {
  return (
    <EmptyState icon={FileQuestion} title="Page not found" description="The page you asked for doesn't exist.">
      <Link to="/" className={buttonVariants({ variant: "outline", className: "mt-2" })}>
        Back to dashboard
      </Link>
    </EmptyState>
  );
}
