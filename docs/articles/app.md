---
title: Dashboard
---

# Hobgoblin dashboard

[Open the Hobgoblin dashboard](../app/)

Use desktop Chrome or Edge and connect the device by USB. Select **Connect** and choose the Hobgoblin port in the browser picker. The dashboard puts the device in Active mode and starts receiving events.

The Basic view shows the live timeline, digital inputs, digital outputs, and three analog channels. Click an output tile to toggle it. Toggling a line stops any pulse train on that line. Output tiles show High or Low from device readback and show Pulsing while a train is running.

The timeline uses Harp timestamps for analog samples, digital input changes, and digital output levels. For pulse trains with reporting enabled, the trace rises at each reported pulse start and falls after the configured width. Pause freezes the display while acquisition continues.

In Advanced, select an output to configure and run a finite or continuous pulse train. To change which lines report pulse starts, select the lines and click **Apply reporting**. See [Device](device.md) for pulse timing and event limits.
