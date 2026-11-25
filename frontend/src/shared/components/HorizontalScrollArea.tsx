import { useEffect, useRef, useState } from "react";
import type { ReactNode, RefObject, UIEvent } from "react";
import "../styles/horizontalScrollArea.css";

type Props = {
  children: ReactNode;
  className: string;
  label: string;
  scrollRef?: RefObject<HTMLDivElement | null>;
  onScroll?: (event: UIEvent<HTMLDivElement>) => void;
};

export function HorizontalScrollArea({ children, className, label, scrollRef, onScroll }: Props) {
  const localRef = useRef<HTMLDivElement>(null);
  const [hasLeft, setHasLeft] = useState(false);
  const [hasRight, setHasRight] = useState(false);
  const [hasScrolled, setHasScrolled] = useState(false);

  useEffect(() => {
    const element = localRef.current;
    if (!element) return;
    const update = () => {
      setHasLeft(element.scrollLeft > 2);
      setHasRight(element.scrollLeft + element.clientWidth < element.scrollWidth - 2);
    };
    const observer = new ResizeObserver(update);
    observer.observe(element);
    if (element.firstElementChild) observer.observe(element.firstElementChild);
    update();
    return () => observer.disconnect();
  }, [children]);

  return (
    <div className="horizontal-scroll-area">
      {hasRight && !hasScrolled && <p className="horizontal-scroll-area__hint">Svep i sidled för att se mer <span aria-hidden="true">→</span></p>}
      <div className={`horizontal-scroll-area__frame${hasLeft ? " horizontal-scroll-area__frame--left" : ""}${hasRight ? " horizontal-scroll-area__frame--right" : ""}`}>
        <div
          ref={(element) => { localRef.current = element; if (scrollRef) scrollRef.current = element; }}
          className={className}
          role="region"
          aria-label={label}
          tabIndex={0}
          onScroll={(event) => {
            const element = event.currentTarget;
            setHasLeft(element.scrollLeft > 2);
            setHasRight(element.scrollLeft + element.clientWidth < element.scrollWidth - 2);
            if (element.scrollLeft > 2) setHasScrolled(true);
            onScroll?.(event);
          }}
        >{children}</div>
      </div>
    </div>
  );
}
