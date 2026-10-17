// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;

namespace MeleeTerraria.Common.Engine
{
	/// <summary>Each step observer runs even when an earlier observer fails.</summary>
	internal sealed class StepSubscribers<TPlayer, TSession>
	{
		private readonly HashSet<Delegate> _failed = new();
		public void Invoke(Action<TPlayer, TSession> subscribers, TPlayer player, TSession session, Action<string> log)
		{
			if (subscribers == null) return;
			foreach (Action<TPlayer, TSession> handler in subscribers.GetInvocationList())
			{
				try { handler(player, session); }
				catch (Exception e)
				{
					if (_failed.Add(handler))
						log("[engine] AfterStep handler " + handler.Method.DeclaringType?.FullName + "." +
						    handler.Method.Name + " failed (logged once): " + e);
				}
			}
		}
	}
}
