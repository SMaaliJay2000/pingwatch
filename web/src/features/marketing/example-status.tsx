import { Pill } from "@/components/pill";
import { CircleCheckIcon, CircleXIcon } from "lucide-react";
import { styleFor } from "@/features/status-pages/day-styles";

// Made up, to show what a status page looks like. The caption says so.
const services = [
  { name: "Website", up: true, poorDays: { 11: 99, 31: 99 } },
  { name: "API", up: true, poorDays: { 22: 90 } },
  { name: "Checkout", up: false, poorDays: { 44: 90 } },
];

const days = Array.from({ length: 45 }, (_, index) => index);

export function ExampleStatus() {
  return (
    <figure className="mt-4 grid w-full max-w-2xl gap-3">
      <div
        aria-hidden="true"
        className="grid divide-y rounded-2xl bg-card text-left shadow-xl ring-1 ring-foreground/8"
      >
        {services.map((service) => (
          <div key={service.name} className="grid gap-2.5 px-5 py-4">
            <div className="flex items-center justify-between gap-3">
              <span className="font-medium">{service.name}</span>
              <Pill
                tone={service.up ? "good" : "bad"}
                icon={service.up ? CircleCheckIcon : CircleXIcon}
              >
                {service.up ? "Up" : "Down"}
              </Pill>
            </div>
            <div className="flex h-7 gap-[3px]">
              {days.map((day) => {
                const poor: Partial<Record<number, number>> = service.poorDays;
                return (
                  <span
                    key={day}
                    className={`min-w-0 flex-1 rounded-xs ${styleFor(poor[day] ?? 100).color}`}
                  />
                );
              })}
            </div>
          </div>
        ))}
      </div>
      <figcaption className="text-sm text-muted-foreground">
        An example of a status page, with made-up services.
      </figcaption>
    </figure>
  );
}
