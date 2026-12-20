import { StrictMode } from "react";
import { createRoot } from "react-dom/client";
import "../styles.css";
import "./companion.css";
import { Companion } from "./Companion";

// panel.html, video_component.html and mobile.html: the format is on the page's body.
const format = document.body.dataset.format ?? "panel";

createRoot(document.getElementById("root")!).render(
  <StrictMode>
    <Companion format={format} />
  </StrictMode>,
);
