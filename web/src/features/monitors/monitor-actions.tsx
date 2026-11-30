import { useMutation, useQueryClient } from "@tanstack/react-query";
import { PauseIcon, PencilIcon, PlayIcon, Trash2Icon } from "lucide-react";
import { Link, useNavigate } from "react-router";
import { ProblemAlert } from "@/components/problem-alert";
import {
  AlertDialog,
  AlertDialogAction,
  AlertDialogCancel,
  AlertDialogContent,
  AlertDialogDescription,
  AlertDialogFooter,
  AlertDialogHeader,
  AlertDialogTitle,
  AlertDialogTrigger,
} from "@/components/ui/alert-dialog";
import { Button } from "@/components/ui/button";
import { api } from "@/lib/api";
import type { Monitor } from "@/lib/types";

export function MonitorActions({ monitor }: { monitor: Monitor }) {
  const navigate = useNavigate();
  const queryClient = useQueryClient();
  const paused = monitor.status === "paused";

  const toggle = useMutation({
    mutationFn: () =>
      api<Monitor>(`/monitors/${monitor.id}/${paused ? "resume" : "pause"}`, {
        method: "POST",
      }),
    onSuccess: () => queryClient.invalidateQueries(),
  });
  const remove = useMutation({
    mutationFn: () =>
      api<void>(`/monitors/${monitor.id}`, { method: "DELETE" }),
    onSuccess: async () => {
      await navigate("/app", { replace: true });
      // Dropped, not refetched: asking for a deleted monitor would only fail.
      queryClient.removeQueries({ queryKey: ["monitors", monitor.id] });
      await queryClient.invalidateQueries();
    },
  });

  return (
    <div className="grid gap-3">
      <div className="flex flex-wrap gap-2">
        <Button asChild variant="outline">
          <Link to={`/app/monitors/${monitor.id}/edit`}>
            <PencilIcon />
            Edit
          </Link>
        </Button>
        <Button
          variant="outline"
          disabled={toggle.isPending}
          onClick={() => toggle.mutate()}
        >
          {paused ? <PlayIcon /> : <PauseIcon />}
          {paused ? "Resume" : "Pause"}
        </Button>
        <AlertDialog>
          <AlertDialogTrigger asChild>
            <Button variant="destructive" disabled={remove.isPending}>
              <Trash2Icon />
              Delete
            </Button>
          </AlertDialogTrigger>
          <AlertDialogContent>
            <AlertDialogHeader>
              <AlertDialogTitle>Delete {monitor.name}?</AlertDialogTitle>
              <AlertDialogDescription>
                Its checks and incidents are deleted too. This can't be undone.
                To stop checks and keep the history, pause it instead.
              </AlertDialogDescription>
            </AlertDialogHeader>
            <AlertDialogFooter>
              <AlertDialogCancel>Cancel</AlertDialogCancel>
              <AlertDialogAction
                variant="destructive"
                onClick={() => remove.mutate()}
              >
                Delete monitor
              </AlertDialogAction>
            </AlertDialogFooter>
          </AlertDialogContent>
        </AlertDialog>
      </div>
      <ProblemAlert error={toggle.error ?? remove.error} />
    </div>
  );
}
