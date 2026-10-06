import { StrictMode } from "react";
import { createRoot } from "react-dom/client";
import { ClarusApp } from "./app/ClarusApp";

createRoot(document.getElementById("root")!).render(
  <StrictMode>
    <ClarusApp />
  </StrictMode>,
);
