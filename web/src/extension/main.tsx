import { StrictMode } from "react";
import { createRoot } from "react-dom/client";
import "../styles.css";
import "../stream.css";
import "./extension.css";
import { Extension } from "./Extension";

createRoot(document.getElementById("root")!).render(
  <StrictMode>
    <Extension />
  </StrictMode>,
);
