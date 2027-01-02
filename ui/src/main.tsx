import { StrictMode } from "react";
import { createRoot } from "react-dom/client";
import "./index.css";
import "./redesign.css";
import { initBridge } from "./bridge";
import App from "./App";

initBridge();

createRoot(document.getElementById("root")!).render(
  <StrictMode>
    <App />
  </StrictMode>
);
